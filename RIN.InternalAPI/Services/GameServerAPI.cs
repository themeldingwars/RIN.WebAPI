using System.Threading.Channels;
using ProtoBuf.Grpc;
using RIN.Core.DB;
using RIN.Core.Models.DB;
using RIN.InternalAPI.Models;

namespace RIN.InternalAPI.Services
{
    public class GameServerAPI : IGameServerAPI
    {
        private readonly DB Db;
        private readonly ILogger<GameServerAPI> Logger;
        private readonly DbEventBus EventBus;
        private readonly IHostApplicationLifetime Lifetime;
        private readonly FriendPresenceRegistry Presence;

        // How long a character has to stay offline before its friends and army are told it logged out
        private static readonly TimeSpan LogoutNoticeDelay = TimeSpan.FromSeconds(60);

        public GameServerAPI(DB db, ILogger<GameServerAPI> logger, DbEventBus eventBus, IHostApplicationLifetime lifetime, FriendPresenceRegistry presence)
        {
            Db     = db;
            Logger = logger;
            EventBus = eventBus;
            Lifetime = lifetime;
            Presence = presence;
        }

        public async ValueTask<PingResp> Ping(PingReq req)
        {
            var resp = new PingResp
            {
                ClientSentTime   = req.SentTime,
                ServerReciveTime = DateTime.UtcNow
            };

            return resp;
        }

        /// <summary>
        /// The login gate. Checks the ticket payload the client delivered (35 bytes, "R5 " header included)
        /// and, when a character was asked for, that the character belongs to that ticket's account. PIN
        /// passes the bytes through untouched - only RIN generated them, so only RIN can check them. A
        /// ticket works for every login until it expires. The ticket is never logged.
        /// </summary>
        public async ValueTask<LoginAuthorizationResponse> AuthorizeLogin(LoginAuthorizationRequest req)
        {
            var resp = new LoginAuthorizationResponse
            {
                Reason        = LoginAuthorizationReasons.DB_ERROR,
                CharacterGuid = req.CharacterGuid
            };

            var check = await Db.ValidateLoginTicket(req.Ticket);
            if (check == null || check.Status != LoginTicketStatus.Valid) {
                resp.Reason = check?.Status switch {
                    LoginTicketStatus.Malformed => LoginAuthorizationReasons.TICKET_MALFORMED,
                    LoginTicketStatus.Unknown   => LoginAuthorizationReasons.TICKET_UNKNOWN,
                    LoginTicketStatus.Expired   => LoginAuthorizationReasons.TICKET_EXPIRED,
                    _                           => LoginAuthorizationReasons.DB_ERROR
                };

                Logger.LogWarning("AuthorizeLogin: rejected a login attempt ({reason})", resp.Reason);
                return resp;
            }

            var account = check.Account!;

            resp.Authorized     = true;
            resp.Reason         = LoginAuthorizationReasons.OK;
            resp.AccountId      = account.account_id;
            resp.IsDev          = account.is_dev;
            resp.CharacterLimit = account.character_limit;

            // CharacterGuid 0 means "authorise the ticket only", before a character has been picked.
            if (req.CharacterGuid == 0)
                return resp;

            var character = await Db.GetLoginCharacter((long) req.CharacterGuid);
            if (character == null) {
                resp.Authorized = false;
                resp.Reason     = LoginAuthorizationReasons.CHARACTER_NOT_FOUND;
                Logger.LogWarning("AuthorizeLogin: account {accountId} asked for unknown character {characterGuid}",
                                  account.account_id, req.CharacterGuid);
                return resp;
            }

            resp.CharacterGuid  = (ulong) character.character_guid;
            resp.CharacterName  = character.name;
            resp.CharacterIsDev = character.is_dev;

            if (character.account_id != account.account_id) {
                resp.Authorized = false;
                resp.Reason     = LoginAuthorizationReasons.CHARACTER_NOT_ON_ACCOUNT;
                Logger.LogWarning("AuthorizeLogin: character {characterGuid} belongs to account {owner}, not {accountId}",
                                  character.character_guid, character.account_id, account.account_id);
                return resp;
            }

            if (character.is_deleted) {
                resp.Authorized = false;
                resp.Reason     = LoginAuthorizationReasons.CHARACTER_DELETED;
                Logger.LogWarning("AuthorizeLogin: account {accountId} asked for deleted character {characterGuid}",
                                  account.account_id, character.character_guid);
                return resp;
            }

            return resp;
        }

        public async ValueTask<CharacterAndBattleframeVisuals> GetCharacterAndBattleframeVisuals(CharacterID req)
        {
            var result    = await Db.GetBasicCharacterAndVisualData(req.ID);
            var bfVisuals = PlayerBattleframeVisuals.CreateDefault();

            var resp = new CharacterAndBattleframeVisuals
            {
                CharacterInfo      = result.info,
                CharacterVisuals   = result.visuals,
                BattleframeVisuals = bfVisuals
            };

            return resp;
        }

        public async ValueTask<CharacterUnlocksResponse> GetCharacterUnlocks(CharacterID req)
        {
            var dbUnlocks = await Db.GetCharacterUnlocks(req.ID);

            var resp = new CharacterUnlocksResponse();

            foreach (var unlock in dbUnlocks)
            {
                resp.Unlocks.Add(new CharacterUnlockEntry
                {
                    UnlockType = unlock.unlockType,
                    UnlockId   = (uint)unlock.unlockId,
                    FrameId    = (uint)unlock.frameId
                });
            }

            return resp;
        }

        public async ValueTask<CharacterAchievementsResponse> GetCharacterAchievements(CharacterID req)
        {
            var dbAchievements = await Db.GetCharacterAchievements(req.ID);
            var dbCounters     = await Db.GetCharacterAchievementCounters(req.ID);

            return new CharacterAchievementsResponse
            {
                Completed = dbAchievements.Select(x => new CharacterAchievement { AchievementId = (uint)x.achievementId, CompletedAt = (uint)x.completedAt }).ToList(),
                Counters  = dbCounters.Select(x => new CharacterAchievementCounter { Name = x.counter, Value = (uint)x.value }).ToList()
            };
        }

        /// <summary>
        /// Writes the achievements and counters that changed. Unlike a command over the stream this answers, so the
        /// game server can try again.
        /// </summary>
        public async ValueTask<SaveCharacterAchievementsResp> SaveCharacterAchievements(SaveCharacterAchievementsReq req)
        {
            var saved = await Db.SaveCharacterAchievements((long)req.CharacterGuid,
                                                           req.Completed.Select(x => (int)x.AchievementId).ToArray(),
                                                           req.Completed.Select(x => (long)x.CompletedAt).ToArray(),
                                                           req.Counters.Select(x => x.Name).ToArray(),
                                                           req.Counters.Select(x => (long)x.Value).ToArray());

            if (!saved)
                Logger.LogError("SaveCharacterAchievements: couldn't save the progress of {characterGuid}", req.CharacterGuid);

            return new SaveCharacterAchievementsResp { Success = saved };
        }

        public async ValueTask<BattleframeProgressionResponse> GetBattleframeProgression(CharacterID req)
        {
            var dbProgression = await Db.GetBattleframeProgression(req.ID);

            var resp = new BattleframeProgressionResponse();

            foreach (var battleframe in dbProgression!)
            {
                resp.Progression.Add(new BattleframeProgressionEntry
                {
                    BattleframeSdbId = (uint)battleframe.battleframe_sdb_id,
                    BattleframeGuid  = (ulong)battleframe.id,
                    Level            = (uint)battleframe.level,
                    CurrentXp        = (ulong)battleframe.current_xp,
                    LifetimeXp       = (ulong)battleframe.lifetime_xp,
                    EliteLevel       = (uint)battleframe.elite_level,
                    CurrentEliteXp   = (ulong)battleframe.current_elite_xp,
                    LifetimeEliteXp  = (ulong)battleframe.lifetime_elite_xp,
                    ElitePoints      = (uint)battleframe.elite_points,
                    Bandwidth        = (uint)battleframe.bandwidth,
                    PreviousUpgrades = battleframe.previous_upgrades.Select(x => new BattleframeUpgradeEntry
                    {
                        UpgradeId = (uint)x.upgrade_id,
                        Count     = (uint)x.count
                    }).ToList(),
                    AvailableUpgrades = battleframe.available_upgrades.Select(x => new BattleframeAvailableUpgradeEntry
                    {
                        UpgradeIndex   = (uint)x.upgrade_index,
                        UpgradeId      = (uint)x.upgrade_id,
                        Category       = (uint)x.category,
                        StatValue      = x.stat_value,
                        Count          = x.count.HasValue ? (uint?)x.count.Value : null,
                        ItemSdbId      = x.item_sdb_id.HasValue ? (uint?)x.item_sdb_id.Value : null,
                        LocalizationId = (uint)x.localization_id
                    }).ToList()
                });
            }

            return resp;
        }

        public async ValueTask<TransferCharacterResp> TransferCharacter(TransferCharacterReq req)
        {
            var saved = await Db.UpdateCharacterAfterGameSession((long)req.CharacterId, (int)req.ZoneId, (int)req.OutpostId, (int)req.TimePlayed);

            return new TransferCharacterResp { Success = saved };
        }

        public async ValueTask<SettleWalletChargeResp> SettleWalletCharge(SettleWalletChargeReq req)
        {
            var settlement = Guid.TryParse(req.PaymentId, out var paymentId)
                ? await Db.SettleWalletCharge(req.Kind, req.Id, (long)req.CharacterGuid, req.Paid, paymentId)
                : WalletChargeSettlement.Error;

            if (settlement == WalletChargeSettlement.Error)
                Logger.LogError("SettleWalletCharge: couldn't settle charge {kind}/{id} of {characterGuid}, paid {paid}",
                                req.Kind, req.Id, req.CharacterGuid, req.Paid);
            else
                Logger.LogInformation("SettleWalletCharge: charge {kind}/{id} of {characterGuid}, paid {paid}: kept {kept}, status {status}",
                                      req.Kind, req.Id, req.CharacterGuid, req.Paid, settlement.Kept, settlement.Status);

            return new SettleWalletChargeResp { Kept = settlement.Kept, Status = settlement.Status };
        }

        public async ValueTask<CurrencyDeliveriesResponse> ClaimCurrencyDeliveries(CharacterID req)
        {
            var resp    = new CurrencyDeliveriesResponse();
            var claimed = await Db.ClaimCurrencyDeliveries(req.ID);

            if (claimed == null)
            {
                Logger.LogError("ClaimCurrencyDeliveries: couldn't claim the deliveries of {characterGuid}", req.ID);
                return resp;
            }

            foreach (var delivery in claimed)
            {
                resp.Deliveries.Add(new CurrencyDelivery { SdbId = (uint)delivery.sdb_id, Quantity = (uint)delivery.quantity });
                Logger.LogInformation("ClaimCurrencyDeliveries: {characterGuid} claimed {quantity} of {sdbId}", req.ID, delivery.quantity, delivery.sdb_id);
            }

            return resp;
        }

        public async ValueTask<RedBeanBalanceResponse> GetRedBeanBalance(CharacterID req)
        {
            var balance = await Db.GetRedBeanBalance(req.ID);

            return new RedBeanBalanceResponse { Found = balance.HasValue, Balance = balance ?? 0 };
        }

        public async ValueTask<CharacterFriendsResponse> GetCharacterFriends(CharacterID req)
        {
            var dbFriends = await Db.GetCharacterFriends(req.ID);

            return new CharacterFriendsResponse
            {
                Friends = dbFriends.Select(ToWireFriend).ToList()
            };
        }

        /// <summary>
        /// Adds a friend by name, which sends a request or accepts one, removes one, which ends a friendship,
        /// takes back a request or declines one, or sets the note on one. Unlike a command over the stream this
        /// answers, so the game server can tell both players what happened.
        /// </summary>
        public async ValueTask<UpdateCharacterFriendResp> UpdateCharacterFriend(UpdateCharacterFriendReq req)
        {
            var characterGuid = (long)req.CharacterGuid;
            var note          = req.HasNote ? req.Note : null;

            (FriendUpdateStatus status, CharacterFriendRow friend)? result = req.Action switch {
                UpdateCharacterFriendActions.ADD      => await Db.AddCharacterFriend(characterGuid, req.FriendName, note),
                UpdateCharacterFriendActions.SET_NOTE => await Db.SetCharacterFriendNote(characterGuid, req.FriendName, note ?? string.Empty),
                UpdateCharacterFriendActions.REMOVE   => await Db.RemoveCharacterFriend(characterGuid, req.FriendName),
                _                                     => null
            };

            if (result == null)
            {
                Logger.LogWarning("UpdateCharacterFriend: {characterGuid} sent unknown action {action} for {friendName}",
                                  req.CharacterGuid, req.Action, req.FriendName);
                return new UpdateCharacterFriendResp { Reason = UpdateCharacterFriendReasons.INVALID_ACTION };
            }

            var (status, friend) = result.Value;

            var resp = new UpdateCharacterFriendResp
            {
                Reason = status switch {
                    FriendUpdateStatus.Requested => UpdateCharacterFriendReasons.REQUESTED,
                    FriendUpdateStatus.Accepted  => UpdateCharacterFriendReasons.ACCEPTED,
                    FriendUpdateStatus.Unchanged => UpdateCharacterFriendReasons.UNCHANGED,
                    FriendUpdateStatus.Removed   => UpdateCharacterFriendReasons.REMOVED,
                    FriendUpdateStatus.Cancelled => UpdateCharacterFriendReasons.CANCELLED,
                    FriendUpdateStatus.Declined  => UpdateCharacterFriendReasons.DECLINED,
                    FriendUpdateStatus.NotFound  => UpdateCharacterFriendReasons.NOT_FOUND,
                    FriendUpdateStatus.Self      => UpdateCharacterFriendReasons.SELF,
                    _                            => UpdateCharacterFriendReasons.DB_ERROR
                }
            };

            if (friend != null)
            {
                resp.Friend = ToWireFriend(friend);
                if (Presence.TryGet(resp.Friend.CharacterGuid, out var friendPresence))
                    resp.FriendPresence = friendPresence;
            }

            Logger.LogInformation("UpdateCharacterFriend: {characterGuid} {action} {friendName}: {reason}",
                                  req.CharacterGuid, req.Action, req.FriendName, resp.Reason);

            // The game server that asked tells its own player, the other character may be on any game server
            var kind = status switch {
                FriendUpdateStatus.Requested => FriendNotificationKinds.REQUEST,
                FriendUpdateStatus.Accepted  => FriendNotificationKinds.ACCEPTED,
                FriendUpdateStatus.Declined  => FriendNotificationKinds.DECLINED,
                FriendUpdateStatus.Removed   => FriendNotificationKinds.REMOVED,
                FriendUpdateStatus.Cancelled => FriendNotificationKinds.REMOVED,
                _                            => 0u
            };

            if (kind != 0)
            {
                var self = await Db.GetLoginCharacter(characterGuid);
                var notification = new FriendNotification
                {
                    TargetGuids = [resp.Friend!.CharacterGuid],
                    Kind        = kind,
                    FromGuid    = req.CharacterGuid,
                    FromName    = self?.name ?? string.Empty
                };

                if (kind == FriendNotificationKinds.ACCEPTED && Presence.TryGet(req.CharacterGuid, out var selfPresence))
                    notification.FromPresence = selfPresence;

                EventBus.Publish(notification);
            }

            return resp;
        }

        /// <summary>
        /// Keeps the presence of a character and tells its online friends, wherever they are. When asked, the
        /// character is also told about its friends that are online.
        /// </summary>
        private async Task SetFriendPresence(SetFriendPresence report, Guid owner)
        {
            if (report.Presence != null)
            {
                var cameOnline = Presence.Set(report.CharacterGuid, report.Name, report.Presence, owner);
                var wasLeaving = Presence.CancelLeaving(report.CharacterGuid);

                // A character back within the wait only changed zones, it neither left nor arrived
                if (cameOnline && !wasLeaving && !report.Resync)
                    await PublishLoginNotice(report.CharacterGuid, report.Name, true);

                await Db.SetCharacterOnline((long)report.CharacterGuid, (int)report.Presence.ZoneId);
            }
            else if (Presence.Remove(report.CharacterGuid, owner))
            {
                await Db.SetCharacterOffline((long)report.CharacterGuid);

                if (report.MayReturn)
                    AnnounceLogoutLater(report.CharacterGuid, report.Name);
                else
                    await PublishLoginNotice(report.CharacterGuid, report.Name, false);
            }
            else
            {
                // Already offline, or online again on another game server
                return;
            }

            var onlineFriends = await GetOnlineFriends(report.CharacterGuid);
            if (onlineFriends.Count == 0)
                return;

            EventBus.Publish(new FriendNotification
            {
                TargetGuids  = onlineFriends.Select(f => (ulong)f.friend_guid).ToList(),
                Kind         = report.Presence != null ? FriendNotificationKinds.ONLINE : FriendNotificationKinds.OFFLINE,
                FromGuid     = report.CharacterGuid,
                FromName     = report.Name,
                FromPresence = report.Presence
            });

            if (report.Presence == null || !report.SendFriends)
                return;

            foreach (var friend in onlineFriends)
            {
                if (!Presence.TryGet((ulong)friend.friend_guid, out var friendPresence))
                    continue;

                EventBus.Publish(new FriendNotification
                {
                    TargetGuids  = [report.CharacterGuid],
                    Kind         = FriendNotificationKinds.ONLINE,
                    FromGuid     = (ulong)friend.friend_guid,
                    FromName     = friend.name,
                    FromPresence = friendPresence
                });
            }
        }

        // The game server behind a stream is gone, so are the characters it reported
        private async Task ClearFriendPresence(Guid owner)
        {
            foreach (var (characterGuid, name) in Presence.RemoveOwnedBy(owner))
            {
                // The game server may just be reconnecting, it reports its players again within the wait
                AnnounceLogoutLater(characterGuid, name);
                await Db.SetCharacterOffline((long)characterGuid);

                var onlineFriends = await GetOnlineFriends(characterGuid);
                if (onlineFriends.Count == 0)
                    continue;

                EventBus.Publish(new FriendNotification
                {
                    TargetGuids = onlineFriends.Select(f => (ulong)f.friend_guid).ToList(),
                    Kind        = FriendNotificationKinds.OFFLINE,
                    FromGuid    = characterGuid,
                    FromName    = name
                });
            }
        }

        /// <summary>
        /// Announces a logout once the character has stayed offline for LogoutNoticeDelay, for the logouts that are
        /// likely to be followed by a login: a zone transfer is a logout and a login again, a player whose client
        /// timed out or crashed often logs straight back in, and a game server losing its stream reports its players
        /// again. A player logging out themselves is announced at once.
        /// </summary>
        private void AnnounceLogoutLater(ulong characterGuid, string name)
        {
            var cts = Presence.BeginLeaving(characterGuid);

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(LogoutNoticeDelay, cts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                if (Presence.EndLeaving(characterGuid, cts) && !Presence.IsOnline(characterGuid))
                    await PublishLoginNotice(characterGuid, name, false);
            });
        }

        /// <summary>
        /// Puts a line in the chat of the online friends and army mates of a character that logged in or out. A
        /// friend that is also in the army only gets the friend line.
        /// </summary>
        private async Task PublishLoginNotice(ulong characterGuid, string name, bool loggedIn)
        {
            try
            {
                var friends = (await GetOnlineFriends(characterGuid)).Select(f => (ulong)f.friend_guid).ToHashSet();
                var mates = (await Db.GetArmyMates((long)characterGuid))
                            .Select(g => (ulong)g)
                            .Where(g => Presence.IsOnline(g) && !friends.Contains(g))
                            .ToList();

                if (friends.Count > 0)
                {
                    EventBus.Publish(new FriendNotification
                    {
                        TargetGuids = friends.ToList(),
                        Kind        = loggedIn ? FriendNotificationKinds.FRIEND_LOGIN : FriendNotificationKinds.FRIEND_LOGOUT,
                        FromGuid    = characterGuid,
                        FromName    = name
                    });
                }

                if (mates.Count > 0)
                {
                    EventBus.Publish(new FriendNotification
                    {
                        TargetGuids = mates,
                        Kind        = loggedIn ? FriendNotificationKinds.ARMY_LOGIN : FriendNotificationKinds.ARMY_LOGOUT,
                        FromGuid    = characterGuid,
                        FromName    = name
                    });
                }
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Couldn't announce that {characterGuid} logged {direction}", characterGuid, loggedIn ? "in" : "out");
            }
        }

        // Requests don't get presence, only friends do
        private async Task<List<CharacterFriendRow>> GetOnlineFriends(ulong characterGuid)
        {
            var friends = await Db.GetCharacterFriends((long)characterGuid);
            return friends.Where(f => f.status == CharacterFriendStatus.Friend && Presence.IsOnline((ulong)f.friend_guid)).ToList();
        }

        public async ValueTask<CharacterInventoryResponse> GetCharacterInventory(CharacterID req)
        {
            var dbInventory = await Db.GetCharacterInventory(req.ID);

            var resp = new CharacterInventoryResponse();

            foreach (var item in dbInventory.items)
            {
                resp.Items.Add(new CharacterItem
                {
                    Guid         = (ulong)item.item_guid,
                    SdbId        = (uint)item.sdb_id,
                    SubInventory = (uint)item.sub_inventory,
                    DynamicFlags = (uint)item.dynamic_flags,
                    Durability   = (uint)item.durability,
                    Modules      = item.modules.Select(x => new ItemModule
                    {
                        SlotIndex   = (uint)x.slot_index,
                        ModuleSdbId = (uint)x.module_sdb_id
                    }).ToList(),
                });
            }

            foreach (var res in dbInventory.resources)
            {
                resp.Resources.Add(new CharacterResource
                {
                    SdbId        = (uint)res.sdb_id,
                    Quantity     = (uint)res.quantity,
                    SubInventory = (uint)res.sub_inventory,
                });
            }

            foreach (var loadout in dbInventory.loadouts)
            {
                resp.Loadouts.Add(new CharacterLoadout
                {
                    LoadoutId   = loadout.loadout_id,
                    ChassisId   = loadout.chassis_id,
                    LoadoutName = loadout.loadout_name,
                    LoadoutType = loadout.loadout_type,
                });
            }

            foreach (var slot in dbInventory.slots)
            {
                resp.Slots.Add(new CharacterLoadoutSlotEntry
                {
                    LoadoutId = slot.loadout_id,
                    ConfigId  = (uint)slot.config_id,
                    SlotIndex = (uint)slot.slot_index,
                    ItemGuid  = slot.item_guid,
                });
            }

            foreach (var perk in dbInventory.perks)
            {
                resp.LoadoutPerks.Add(new CharacterLoadoutPerkEntry
                {
                    LoadoutId     = perk.loadout_id,
                    PerkItemSdbId = (uint)perk.perk_item_sdb_id,
                    Level         = (uint)perk.level,
                });
            }

            // Visual sets come back exactly as they were stored: same order, same floats. Any conversion for a
            // game client or the web API belongs on the side that needs it, not here.
            foreach (var set in dbInventory.visuals)
            {
                resp.Visuals.Add(new CharacterLoadoutVisualsEntry
                {
                    LoadoutId = set.loadout_id,
                    ConfigId  = (uint)set.config_id,
                    Visuals   = set.visuals.Select(ToWireVisual).ToList(),
                });
            }

            return resp;
        }

        public async IAsyncEnumerable<Event> Stream(IAsyncEnumerable<Command> commands, CallContext context = default)
        {
            var channel = Channel.CreateUnbounded<Event>();
            var subscriptionId = EventBus.Subscribe(channel);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken, Lifetime.ApplicationStopping);
            var token = cts.Token;
            var commandsTask = ReadCommands(commands, channel, subscriptionId, token);

            Logger.LogInformation("GameServer stream {subscriptionId} opened", subscriptionId);

            try
            {
                while (true)
                {
                    Event evt;
                    try
                    {
                        evt = await channel.Reader.ReadAsync(token);
                    }
                    catch (Exception ex)
                    {
                        if (ex is not OperationCanceledException and not ChannelClosedException)
                        {
                            Logger.LogError(ex, "GRPC Stream crashed");
                        }

                        break;
                    }

                    yield return evt;
                }
            }
            finally
            {
                var reason = Lifetime.ApplicationStopping.IsCancellationRequested ? "InternalAPI is shutting down"
                           : context.CancellationToken.IsCancellationRequested ? "GameServer disconnected"
                           : "GameServer closed the stream";

                await cts.CancelAsync();
                channel.Writer.TryComplete();
                EventBus.Unsubscribe(subscriptionId);
                await commandsTask;
                await ClearFriendPresence(subscriptionId);

                Logger.LogInformation("GameServer stream {subscriptionId} closed: {reason}", subscriptionId, reason);
            }
        }

        private async Task ReadCommands(IAsyncEnumerable<Command> commands, Channel<Event> channel, Guid subscriptionId, CancellationToken token)
        {
            try
            {
                await foreach (var command in commands.WithCancellation(token))
                {
                    Logger.LogInformation("Received command: {command}", command);

                    switch (command)
                    {
                        case SetFriendPresence presence:
                            await SetFriendPresence(presence, subscriptionId);
                            break;
                        case SaveGameSessionData data:
                            await Db.UpdateCharacterAfterGameSession((long)data.CharacterId, (int)data.ZoneId, (int)data.OutpostId, (int)data.TimePlayed);
                            break;
                        case SaveLgvRaceFinish race:
                            await Db.SaveLgvRaceFinish((long)race.CharacterGuid, (int)race.LeaderboardId, (long)race.TimeMs);
                            break;
                        case AwardRedBeans award:
                            if (!await Db.AwardRedBeans((long)award.CharacterGuid, award.Amount))
                                Logger.LogError("AwardRedBeans: couldn't give {amount} red beans to the account of {characterGuid}",
                                                award.Amount, award.CharacterGuid);
                            break;
                        case SaveCharacterUnlock unlock:
                            await Db.UpsertCharacterUnlock((long)unlock.CharacterGuid, unlock.UnlockType, (int)unlock.UnlockId, (int)unlock.FrameId);
                            break;
                        case DeleteCharacterUnlock unlock:
                            await Db.DeleteCharacterUnlock((long)unlock.CharacterGuid, unlock.UnlockType, (int)unlock.UnlockId, (int)unlock.FrameId);
                            break;
                        case SaveInventoryItem item:
                            await Db.SaveInventoryItem(
                                (long)item.CharacterGuid,
                                (long)item.ItemGuid,
                                (int)item.SdbId,
                                (short)item.SubInventory,
                                (short)item.DynamicFlags,
                                (int)item.Durability,
                                item.Modules?.Select(x => new InventorySeedModule
                                {
                                    SlotIndex   = (short)x.SlotIndex,
                                    ModuleSdbId = (int)x.ModuleSdbId
                                }).ToList() ?? new List<InventorySeedModule>());
                            await Db.NotifyInventoryUpdated((long)item.CharacterGuid);
                            break;
                        case SaveItemModule saveModule:
                            await Db.SaveItemModule(
                                (long)saveModule.CharacterGuid,
                                (long)saveModule.ItemGuid,
                                (short)saveModule.SlotIndex,
                                (int)saveModule.ModuleSdbId);
                            await Db.NotifyInventoryUpdated((long)saveModule.CharacterGuid);
                            break;
                        case DeleteItemModule deleteModule:
                            await Db.DeleteItemModule(
                                (long)deleteModule.CharacterGuid,
                                (long)deleteModule.ItemGuid,
                                (short)deleteModule.SlotIndex);
                            await Db.NotifyInventoryUpdated((long)deleteModule.CharacterGuid);
                            break;
                        case SaveInventoryResource resource:
                            await Db.SaveInventoryResource(
                                (long)resource.CharacterGuid,
                                (int)resource.SdbId,
                                (int)resource.Quantity,
                                (short)resource.SubInventory);
                            await Db.NotifyInventoryUpdated((long)resource.CharacterGuid);
                            break;
                        case SeedCharacterInventory seed:
                            var items = seed.Items?.Select(x => new InventorySeedItem
                            {
                                ItemGuid = (long)x.ItemGuid,
                                SdbId = (int)x.SdbId,
                                SubInventory = (short)x.SubInventory,
                                DynamicFlags = (short)x.DynamicFlags,
                                Durability = (int)x.Durability,
                                Modules = x.Modules?.Select(m => new InventorySeedModule
                                {
                                    SlotIndex   = (short)m.SlotIndex,
                                    ModuleSdbId = (int)m.ModuleSdbId
                                }).ToList() ?? new List<InventorySeedModule>()
                            }).ToList() ?? new List<InventorySeedItem>();
                            var resources = seed.Resources?.Select(x => new InventorySeedResource
                            {
                                SdbId = (int)x.SdbId,
                                Quantity = (int)x.Quantity,
                                SubInventory = (short)x.SubInventory
                            }).ToList() ?? new List<InventorySeedResource>();
                            var loadouts = seed.Loadouts?.Select(x => new InventorySeedLoadout
                            {
                                LoadoutId = x.LoadoutId,
                                ChassisId = (int)x.ChassisId,
                                LoadoutName = x.LoadoutName,
                                LoadoutType = x.LoadoutType
                            }).ToList() ?? new List<InventorySeedLoadout>();
                            var slots = seed.Slots?.Select(x => new InventorySeedLoadoutSlot
                            {
                                LoadoutId = x.LoadoutId,
                                ConfigId = (short)x.ConfigId,
                                SlotIndex = (short)x.SlotIndex,
                                ItemGuid = (long)x.ItemGuid
                            }).ToList() ?? new List<InventorySeedLoadoutSlot>();
                            var seedVisuals = seed.Visuals?.Select(x => new InventorySeedLoadoutVisual
                            {
                                LoadoutId = x.LoadoutId,
                                ConfigId = (short)x.ConfigId,
                                Visuals = x.Visuals?.Select(ToStoredVisual).ToList() ?? new List<LoadoutVisualEntry>()
                            }).ToList() ?? new List<InventorySeedLoadoutVisual>();
                            await Db.SeedCharacterInventory((long)seed.CharacterGuid, items, resources, loadouts, slots, seedVisuals);
                            await Db.NotifyInventoryUpdated((long)seed.CharacterGuid);
                            break;
                        case SeedCharacterFromTemplate seedTemplate:
                            await Db.SeedCharacterFromTemplate((long)seedTemplate.CharacterGuid, (int)seedTemplate.TemplateId);
                            await Db.NotifyInventoryUpdated((long)seedTemplate.CharacterGuid);
                            break;
                        case DeleteInventoryItem delItem:
                            await Db.DeleteInventoryItem((long)delItem.CharacterGuid, (long)delItem.ItemGuid);
                            await Db.NotifyInventoryUpdated((long)delItem.CharacterGuid);
                            break;
                        case SaveLoadoutSlot slot:
                            await Db.SaveLoadoutSlot(
                                (long)slot.CharacterGuid,
                                slot.LoadoutId,
                                (short)slot.ConfigId,
                                (short)slot.SlotIndex,
                                (long)slot.ItemGuid);
                            await Db.NotifyInventoryUpdated((long)slot.CharacterGuid);
                            break;
                        case DeleteLoadoutSlot delSlot:
                            await Db.DeleteLoadoutSlot(
                                (long)delSlot.CharacterGuid,
                                delSlot.LoadoutId,
                                (short)delSlot.ConfigId,
                                (short)delSlot.SlotIndex);
                            await Db.NotifyInventoryUpdated((long)delSlot.CharacterGuid);
                            break;
                        case SaveCharacterLoadout loadout:
                            await Db.SaveCharacterLoadout(
                                (long)loadout.CharacterGuid,
                                loadout.LoadoutId,
                                loadout.ChassisId,
                                loadout.Visuals,
                                loadout.SlottedItems?.Select(x => new InventoryLoadoutSlotRow
                                {
                                    loadout_id = x.LoadoutId,
                                    config_id = (short)x.ConfigId,
                                    slot_index = (short)x.SlotIndex,
                                    item_guid = x.ItemGuid
                                }).ToList() ?? new List<InventoryLoadoutSlotRow>());
                            await Db.NotifyInventoryUpdated((long)loadout.CharacterGuid);
                            break;
                        case SaveCurrentBattleframe bf:
                            await Db.SetCharacterCurrentBattleframeBySdbId((long)bf.CharacterGuid, bf.ChassisId);
                            break;
                        case SaveBattleframeXp xp:
                            await Db.UpdateBattleframeXp((long)xp.CharacterGuid, (int)xp.BattleframeSdbId, (int)xp.Level, (long)xp.CurrentXp, (long)xp.LifetimeXp);
                            break;
                        case SaveBattleframeEliteXp xp:
                            await Db.UpdateBattleframeEliteXp((long)xp.CharacterGuid, (int)xp.BattleframeSdbId, (int)xp.EliteLevel, (long)xp.CurrentEliteXp, (long)xp.LifetimeEliteXp, (int)xp.ElitePoints);
                            break;
                        case SaveBattleframeUpgrade upgrade:
                            await Db.SaveBattleframeUpgrade((long)upgrade.CharacterGuid, (int)upgrade.BattleframeSdbId, (int)upgrade.UpgradeId, (int)upgrade.Count);
                            break;
                        case ClearBattleframeUpgrades clear:
                            await Db.ClearBattleframeUpgrades((long)clear.CharacterGuid, (int)clear.BattleframeSdbId);
                            break;
                        case SaveBattleframeAvailableUpgrades rolled:
                            await Db.SaveBattleframeAvailableUpgrades(
                                (long)rolled.CharacterGuid,
                                (int)rolled.BattleframeSdbId,
                                rolled.Upgrades?.Select(x => new BattleframeAvailableUpgradeRow
                                {
                                    upgrade_index   = (int)x.UpgradeIndex,
                                    upgrade_id      = (int)x.UpgradeId,
                                    category        = (int)x.Category,
                                    stat_value      = x.StatValue,
                                    count           = x.Count.HasValue ? (int?)x.Count.Value : null,
                                    item_sdb_id     = x.ItemSdbId.HasValue ? (int?)x.ItemSdbId.Value : null,
                                    localization_id = (int)x.LocalizationId
                                }).ToList() ?? new List<BattleframeAvailableUpgradeRow>());
                            break;
                        case SaveLoadoutPerk perk:
                            await Db.SaveLoadoutPerk(
                                (long)perk.CharacterGuid,
                                perk.LoadoutId,
                                (int)perk.PerkItemSdbId,
                                (short)perk.Level);
                            await Db.NotifyInventoryUpdated((long)perk.CharacterGuid);
                            break;
                        case DeleteLoadoutPerk delPerk:
                            await Db.DeleteLoadoutPerk((long)delPerk.CharacterGuid, delPerk.LoadoutId, (int)delPerk.PerkItemSdbId);
                            await Db.NotifyInventoryUpdated((long)delPerk.CharacterGuid);
                            break;
                        case SaveBattleframeBandwidth bandwidth:
                            await Db.UpdateBattleframeBandwidth((long)bandwidth.CharacterGuid, (int)bandwidth.BattleframeSdbId, (int)bandwidth.Bandwidth);
                            break;
                        case SaveLoadoutVisuals visual:
                            await Db.SaveLoadoutVisuals(
                                (long)visual.CharacterGuid,
                                visual.LoadoutId,
                                (short)visual.ConfigId,
                                visual.Visuals?.Select(ToStoredVisual).ToList() ?? new List<LoadoutVisualEntry>());
                            await Db.NotifyInventoryUpdated((long)visual.CharacterGuid);
                            break;
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (IOException)
            {
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Log here as well, as it runs in a separate task and won't be caught by the main loop
                Logger.LogError(ex, "GRPC Stream crashed");
            }
            finally
            {
                channel.Writer.TryComplete();
            }
        }

        // The wire shape and the stored shape of a visual are the same fields; these two only move them across
        // the assembly boundary. Nothing is converted, clamped or reordered in either direction.
        private static LoadoutVisual ToWireVisual(LoadoutVisualEntry entry)
        {
            return new LoadoutVisual
            {
                VisualType = entry.VisualType,
                ItemSdbId  = entry.ItemSdbId,
                Data1      = entry.Data1,
                Data2      = entry.Data2,
                Transform  = entry.Transform ?? new List<float>()
            };
        }

        private CharacterFriendEntry ToWireFriend(CharacterFriendRow friend)
        {
            return new CharacterFriendEntry
            {
                CharacterGuid = (ulong)friend.friend_guid,
                Name          = friend.name,
                Note          = friend.note ?? string.Empty,
                LastSeenAt    = friend.last_seen_at,
                Status        = (uint)friend.status,
                IsOnline      = Presence.IsOnline((ulong)friend.friend_guid)
            };
        }

        private static LoadoutVisualEntry ToStoredVisual(LoadoutVisual visual)
        {
            return new LoadoutVisualEntry
            {
                VisualType = visual.VisualType,
                ItemSdbId  = visual.ItemSdbId,
                Data1      = visual.Data1,
                Data2      = visual.Data2,
                Transform  = visual.Transform ?? new List<float>()
            };
        }
    }
}
