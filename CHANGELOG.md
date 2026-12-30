# Changelog

## [1.0.0] - Unreleased

### Added

- Accounts
  - Create accounts and log in with the client's Red 5 signatures, checking their body hash and time
  - Hand out a login ticket per account, the GameServer authorizes a login through RIN.InternalAPI
  - Change the account's language
  - Two-step login with an authenticator app for the game's own code box, with backup codes and trusted PCs. Setting it up needs a website, its routes are placeholders
- Characters
  - Create, delete and restore characters, with the client's name rules and a deletion queue
  - Change a character's looks through New You
  - Create new characters from named templates with their battleframes and inventory, the test template has every signature weapon and the Accord loadouts
  - Remember where a character logged out and answer the zone transfer once the new zone is saved
- Battleframes and Inventory
  - Battleframe progression with XP, elite points and upgrades
  - Loadouts with perks, bandwidth and visuals per configuration, equipped items follow the loadout slots
  - The inventory with its own schema and a gRPC service for the GameServer
  - Unlocks such as battleframes and titles
  - Garage chassis items, warpaints, patterns and decals
  - Give every loadout its frame's default warpaint, existing loadouts get it through a migration
- Social and Economy
  - Armies
  - Friends lists with requests and presence
  - Leaderboards, including the race times of every race
  - Currency and red bean exchanges, the exchange rate is configurable and defaults to 250 crystite per credit
  - The dashboard's daily rewards and login streak, and the message of the day
- Zones
  - Zone settings, also with the context the client asks for, and the zone queue ids
- Streamed Assets
  - Serve the assets the client streamed from `dl.firefall.com`, the virtual texture and the dialogue banks, from a drop folder with range requests
  - Serve the in-game web host's panel manager and its assets from the same folder
- A response for every other request of the client, so its UI doesn't run into errors, e.g. mail, the squad builder, perk respecs, UI analytics and the host probes
- RIN.InternalAPI, the gRPC service for PIN's GameServer: logins, characters, their visuals, the inventory and an event stream for changes made through the web API
- Operations
  - Health checks and OpenTelemetry
  - A Docker compose setup with PostgreSQL 18.6 and pgAdmin
  - CI on Linux and Windows, versions through Nerdbank.GitVersioning

### Fixed

- Deleting a character raced its own transaction
- A signed request could act on a character of another account
- Account creation swallowed its errors
- Several stubs returned invalid JSON or an empty body the client couldn't parse
- The character list showed other bodysuit and glow colors than the game for some warpaints
