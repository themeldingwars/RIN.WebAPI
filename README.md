# RIN.WebAPI
Web API server for the client

## Setup
* Download and install [Docker](https://www.docker.com/get-started).
    * Local development will most likely want [Docker Desktop](https://hub.docker.com/editions/community/docker-ce-desktop-windows).
* Run `docker compose -p rin_webapi up` from the `docker` folder to start the dev stack.
* Run [SDBBrowser](https://github.com/themeldingwars/SDBrowser) and load an `sdb` file.
* Click `DB` and enter the connection string:
    * `User ID=tmwadmin;Password=change;Host=localhost;Port=5434;Database=TMW;`
* Click `Import` and you should see the log importing the data, wait for it to finish.
* Go to the `sql` folder and run `ImportSchema.bat`
* Open `http://localhost:8081/browser` in your browser and sign in to the postgres admin with the email `tmwlocaldev@tmwlocaldev.net` and password `tmwlocaldev`
    * These are for local development only, **CHANGE THEM** if you deploy this.
* In the DB you should see 2 schemas `sdb` and `webapi`
    * The `public` schema can be ignored.
* To have the game connect to this server open ``Firefall.ini`` in your game install and set ``OperatorHost="https://localhost:5001"`` under the ``[Config]`` section.

## Running RIN
* Compile the latest changes to the `RIN.WebAPI` solution.
* Run the project as `RIN.WEBAPI` or `RIN.WebAPI CMD`.
    * The difference between these two profiles is `CMD` will only launch RIN while the other profile will also launch Swagger (`https://localhost:5001/swagger/index.html`) in your browser for checking endpoints.
    * When prompted about trusting the `ASP.NET Core SSL Certificate`, select `Yes`.
        * It is possible you will need to restart RIN/Docker/Firefall after installing the certificate for them to properly recognize it.
* You will most likely not need to restart `Docker` unless you make DB Schema changes.

## Streaming assets
The client streamed some assets from `dl.firefall.com` instead of installing them: the finest levels of the virtual texture and the dialogue media banks.
RIN serves the `RIN.WebAPI/StreamingAssets` folder at `/dl`, with the range requests the client needs. Set `WebApiConfig:StreamingAssetsPath` to use another folder, or to an empty string to turn it off.
* Put the virtual texture levels in `vtex/static.vtex<N>` and the banks in `AssetStream/<block>/<id>.bnk`, e.g. `AssetStream/00180000/00180091.bnk`.
* A partial bank, like the ones recovered from player caches, needs its `.bnk_ac` next to it. Requests outside the ranges it lists get a 404 instead of the gaps.
* `ingame/` in the same folder stands in for the in-game web host.
* Point the client at it in `Firefall.ini`:
```ini
[FilePaths]
VTRemotePath = "https://localhost:5001/dl/vtex/static.vtex"
AssetStreamPath = "https://localhost:5001/dl/AssetStream/"
```

## Two-step login
An account can ask for a code from an authenticator app on every new PC. The client has the code box built in: RIN answers its login with `ERR_INVALID_COOKIE`, the client asks for the code, trades it for a cookie at `accounts/get_cookie` and signs its calls with that cookie from then on. A PC stays trusted for 30 days after its last use and for 90 days at most.
* Existing databases need `sql/Migrations/2026-12-30-two-step-login.sql` before RIN is updated.
* Set `TwoStep:Key` (or the environment variable `TwoStep__Key`) to a random text of at least 32 characters, e.g. from `openssl rand -hex 32`. Keep it out of the repository and back it up: it encrypts the authenticator secrets, and every setup made with it stops working without it.
* `TwoStep:Issuer` is the server's name in the authenticator app.
* The client can't set two-step up, that needs a website that logs the player in and draws the QR code. `TwoStepController` has a placeholder for each of its routes and says what to call. **Until those are filled in nobody can turn two-step on.**
* Wrong codes are limited per account and address. Behind a reverse proxy RIN sees the proxy's address for everyone, unless [forwarded headers](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer) are set up for it.
* To help a player who lost both the phone and the backup codes, delete the account's rows in `webapi."TwoStep"` and `webapi."TrustedDevices"`.

## Contributing / Updating
If you have made db changes run `sql/ExportSchema.bat` and check in the `webapi_schema.sql` file to make sure the schema changes are shared.

## Tech / libs used
* RIN is built on [.NET 8](https://dotnet.microsoft.com/en-us/download/dotnet/8.0).
