using Microsoft.AspNetCore.Mvc;
using RIN.WebAPI.Models.ClientApi;
using RIN.Core.Common;
using RIN.WebAPI.Utils;
using RIN.Core.ClientApi;
using RIN.Core;
using RIN.Core.DB;
using RIN.Core.Models;
using System.Data;
using RIN.Core.DB.SDB;
using RIN.Core.Utils;

namespace RIN.WebAPI.Controllers
{
    public partial class ClientApiV2
    {
        // Todo: get from db
        [HttpGet("characters/list")]
        [R5SigAuthRequired]
        public async Task<CharacterListResp> ListCharacters()
        {
            var resp = new CharacterListResp
            {
                is_dev           = false,
                rb_balance       = 0,
                name_change_cost = 0,
            };

            var loginResult = await Db.GetLoginData(GetUid()); // temp
            resp.is_dev     = loginResult!.is_dev;
            resp.characters = await Db.GetCharactersForAccount(loginResult.account_id);

            var accountMTX        = await Db.GetAccountMTXData(loginResult.account_id);
            resp.rb_balance       = accountMTX!.rb_balance;
            resp.name_change_cost = accountMTX.name_change_cost;

            await ApplyBattleframeVisuals(resp.characters);

            return resp;
        }

        private async Task ApplyBattleframeVisuals(List<Character> characters)
        {
            var withVisuals = characters.Where(c => c.visuals != null).ToList();
            if (withVisuals.Count == 0)
                return;

            var sets = (await Db.GetBattleframeVisualSets(withVisuals.Select(c => c.character_guid).ToArray()))!.ToList();
            var setsByCharacter = sets.GroupBy(s => s.character_guid).ToDictionary(g => g.Key, g => g.First());

            var chassisIds = withVisuals
                .Select(c => setsByCharacter.TryGetValue(c.character_guid, out var set) ? set.chassis_id : c.frame_sdb_id)
                .Where(id => id != 0)
                .Distinct()
                .ToArray();

            var frameDefaults = (await SDB.GetBattleframeDefaultPalettes(chassisIds))!
                .ToDictionary(d => (int) d.battleframe_sdb_id);

            var parsedSets  = new Dictionary<long, List<LoadoutVisualEntry>>();
            var paletteIds  = new HashSet<long>();

            foreach (var set in sets)
            {
                var parsed = LoadoutVisuals.FromJson(set.visuals_json);
                parsedSets[set.character_guid] = parsed;

                foreach (var visual in parsed)
                    if (visual.VisualType == LoadoutVisualEntry.TypePalette && visual.ItemSdbId != 0)
                        paletteIds.Add(visual.ItemSdbId);
            }

            foreach (var defaults in frameDefaults.Values)
            foreach (var paletteId in new[]
                     {
                         defaults.default_fullbody_palette_id, defaults.default_armor_palette_id,
                         defaults.default_bodysuit_palette_id, defaults.default_glow_palette_id
                     })
                if (paletteId != 0)
                    paletteIds.Add(paletteId);

            var palettes = (await SDB.GetWarpaintPalettesInfo(paletteIds.Select(id => (int) id).ToArray()))!
                .ToDictionary(p => p.id);

            foreach (var character in withVisuals)
            {
                setsByCharacter.TryGetValue(character.character_guid, out var set);
                var chassisId = set != null ? set.chassis_id : character.frame_sdb_id;

                frameDefaults.TryGetValue(chassisId, out var frameDefault);
                parsedSets.TryGetValue(character.character_guid, out var parsed);

                LoadoutVisuals.Build(parsed ?? new List<LoadoutVisualEntry>(), palettes, frameDefault)
                            .ApplyTo(character.visuals!);
            }
        }

        [HttpPost("characters/{characterGuid}/undelete")]
        [R5SigAuthRequired]
        public async Task<object> Undelete(long characterGuid)
        {
            var loginResult = await Db.GetLoginData(GetUid());
            var restore_result = await Db.UndeleteCharacterById(loginResult!.account_id, characterGuid);

            if (restore_result.code == Error.Codes.SUCCESS)
            {
                return true;
            }
            else
            {
                return ReturnError(restore_result, 404);
            }
        }

        [HttpGet("characters/{characterGuid}/visual_loadouts")]
        [R5SigAuthRequired]
        public async Task<object> VisualLoadouts(long characterGuid)
        {
            if (characterGuid != GetCid())
            {
                return ReturnError(Error.Codes.ERR_UNKNOWN, "You can only view your own visual loadouts.", StatusCodes.Status403Forbidden);
            }

            var playerLoadout = await Db.GetBasicCharacterAndVisualData(characterGuid);
            var loadout       = playerLoadout.visuals.AsPlayerVisualLoadout(characterGuid);
            var result        = new List<PlayerVisualLoadout> { loadout };
            return result;
        }

        // TODO: Do purchasing for unowned items
        [HttpPost("characters/{characterGuid}/visual_loadouts/{loadoutIdx}/purchase_and_update")]
        [R5SigAuthRequired]
        public async Task<object> PurchaseAndUpdateVisualLoadout(long characterGuid, int loadoutIdx, [FromBody] PlayerVisualLoadout updates)
        {
            if (characterGuid != GetCid())
            {
                return ReturnError(Error.Codes.ERR_UNKNOWN, "You can only change your own visual loadouts.", StatusCodes.Status403Forbidden);
            }

            var playerLoadout   = await Db.GetBasicCharacterAndVisualData(characterGuid);
            var colors          = await SDB.GetNewCharactersColors(updates.eye_color_id, updates.skin_color_id, updates.hair_color_id);

            playerLoadout.visuals = CharacterUtil.UpdateCharacterVisualsFromGarage(playerLoadout.visuals, updates, colors);

            await Db.UpdateCharacterVisuals(characterGuid, playerLoadout.visuals);

            Logger.LogInformation("Updating player visuals for {characterGuid} on loadout Idx: {loadoutIdx}", characterGuid, loadoutIdx);

            return Content("{}", "application/json");
        }

        // TODO: Implement
        [HttpGet("characters/{characterGuid}/mail")]
        [R5SigAuthRequired]
        public async Task<object> ListMailbox(long characterGuid, [FromQuery(Name = "page")] int page)
        {
            var data = """{ "count": 0, "results": [] }""";

            return Content(data, "application/json");
        }

        // TODO: Implement, an attachment_count of 0 makes the client mark all attachments as claimed
        [HttpPost("characters/{characterGuid}/mail/{messageId}/claim_attachments")]
        [R5SigAuthRequired]
        public async Task<object> ClaimMailAttachments(long characterGuid, long messageId)
        {
            return new { id = messageId, attachment_count = 0 };
        }

        // TOOD: Implement
        [HttpGet("characters/{characterGuid}/market/listings")]
        [R5SigAuthRequired]
        public async Task<object> GetMarketListings(long characterGuid)
        {
            var data = "[]";

            return Content(data, "application/json");
        }

        private Character CreateDefaultChar(string name = "Aero")
        {
            var character = new Character
            {
                character_guid    = 42,
                name              = name,
                unique_name       = name,
                is_dev            = true,
                is_active         = true,
                created_at        = DateTime.Now.AddMonths(-2),
                title_id          = 0,
                time_played_secs  = 0,
                needs_name_change = false,
                max_frame_level   = 20,
                frame_sdb_id      = 76335,
                current_level     = 10,
                gender            = 1,
                current_gender    = "female",
                elite_rank        = 95487,
                last_seen_at      = DateTime.Now,
                visuals = new CharacterBattleframeCombinedVisuals()
                {
                    id     = 0,
                    race   = 0,
                    gender = 1,
                    skin_color = new WebIdValueColor()
                    {
                        id = 118969,
                        value = new WebColor()
                        {
                            color = 4294930822
                        }
                    },
                    voice_set = new WebId()
                    {
                        id = 1033
                    },
                    head = new WebId()
                    {
                        id = 10026
                    },
                    eye_color = new WebIdValueColor()
                    {
                        id = 118980,
                        value = new WebColor()
                        {
                            color = 1633685600
                        }
                    },
                    lip_color = new WebIdValueColor()
                    {
                        id = 1,
                        value = new WebColor()
                        {
                            color = 1
                        }
                    },
                    hair_color = new WebIdValueColor()
                    {
                        id = 77193,
                        value = new WebColor()
                        {
                            color = 1917780001
                        }
                    },
                    facial_hair_color = new WebIdValueColor()
                    {
                        id = 77193,
                        value = new WebColor()
                        {
                            color = 1917780001
                        }
                    },
                    head_accessories = new List<WebIdValueColor>()
                    {
                        new WebIdValueColor()
                        {
                            id = 10117,
                            value = new WebColor()
                            {
                                color = 1211031763
                            }
                        }
                    },
                    ornaments = new List<WebId>(),
                    eyes = new WebId()
                    {
                        id = 10001
                    },
                    hair = new WebIdValueColorId()
                    {
                        id = 10113,
                        color = new WebColorId()
                        {
                            id    = 77193,
                            value = 1917780001
                        }
                    },
                    facial_hair = new WebIdValueColorId()
                    {
                        id = 0,
                        color = new WebColorId()
                        {
                            id    = 77187,
                            value = 1518862368
                        }
                    },
                    glider = new WebId()
                    {
                        id = 0
                    },
                    vehicle = new WebId()
                    {
                        id = 0
                    },
                    //decals      = new List<WebId>(),
                    warpaint_id = 143225,
                    warpaint = new List<uint>()
                        {4216738474, 0, 4216717312, 418250752, 1525350400, 4162844703, 4162844703},
                    decalgradients    = new List<int>(),
                    warpaint_patterns = new List<WebWarpaintPattern>(),
                    visual_overrides  = new List<int>()
                },
                gear = new List<GearSlot>()
                {
                },
                expires_in = 0,
                race       = "human",
                migrations = new List<int>()
            };

            return character;
        }
    }
}