using Microsoft.AspNetCore.Mvc;
using RIN.Core;

namespace RIN.WebAPI.Controllers
{
    /// <summary>
    /// Placeholders for the part of two-step login that needs a website: the 1962 client can ask for a code but has no screen to
    /// set two-step up. Every route answers 501 until there is one. What each has to call is ready in <see cref="Security.TwoStep"/>,
    /// which doesn't check who is asking, so before anything else a route has to know the account from the site's own login
    /// (never from the request) and protect against cross-site requests.
    /// </summary>
    [ApiController]
    [Route("two-step")]
    public class TwoStepController : TmwController
    {
        // TODO: TwoStep.IsOn, the page shows either the setup or the backup codes, PCs and off switch
        [HttpGet("")]
        public IActionResult Status() => NotImplementedYet();

        // TODO: Ask for the password again, then TwoStep.BeginSetup(accountId, email).
        // The page draws the returned uri as a QR code and shows the secret below it for typing in by hand.
        // Draw it on this server or in the browser, never with an online QR service: the uri holds the secret.
        // Don't log either of them and send "Cache-Control: no-store".
        [HttpPost("setup")]
        public IActionResult Setup() => NotImplementedYet();

        // TODO: TwoStep.ConfirmSetup(accountId, code, address) with the first code from the app.
        // This turns two-step on. The page shows the returned backup codes, they can't be shown again.
        [HttpPost("confirm")]
        public IActionResult Confirm() => NotImplementedYet();

        // TODO: TwoStep.NewBackupCodes(accountId, code, address), shown once like the first ones
        [HttpPost("backup-codes")]
        public IActionResult NewBackupCodes() => NotImplementedYet();

        // TODO: Ask for the password again, then TwoStep.TurnOff(accountId, code, address)
        [HttpPost("off")]
        public IActionResult TurnOff() => NotImplementedYet();

        // TODO: TrustedDevices.List(accountId), send the ids and times but never the cookies
        [HttpGet("devices")]
        public IActionResult Devices() => NotImplementedYet();

        // TODO: DB.RemoveTrustedDevice(accountId, id), that PC has to give a code again
        [HttpDelete("devices/{id:long}")]
        public IActionResult ForgetDevice(long id) => NotImplementedYet();

        private ContentResult NotImplementedYet()
            => ReturnError(Error.Codes.ERR_UNKNOWN, "Setting up two-step login needs a website, which this server doesn't have yet", StatusCodes.Status501NotImplemented);
    }
}
