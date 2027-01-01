using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using RIN.Core.DB;
using RIN.Core.DB.SDB;
using RIN.WebAPI.Models;
using RIN.WebAPI.Models.Config;
using RIN.WebAPI.Security;

namespace RIN.WebAPI.Controllers
{
    [ApiController]
    [Route("Clientapi/api/v2")]
    public partial class ClientApiV2 : TmwController
    {
        private readonly ServerDefaultsSettings         ServerDefaults;
        private readonly WebApiConfigSettings           Config;
        private readonly ILogger<OperatorController>    Logger;
        private readonly DB                             Db;
        private readonly SDB                            SDB;
        private readonly TrustedDevices                 TrustedDevices;

        public ClientApiV2(IOptions<ServerDefaultsSettings> serverDefaults, IOptions<WebApiConfigSettings> config, ILogger<OperatorController> logger, DB db, SDB sdb, TrustedDevices trustedDevices)
        {
            ServerDefaults = serverDefaults.Value;
            Config         = config.Value;
            Logger         = logger;
            Db             = db;
            SDB            = sdb;
            TrustedDevices = trustedDevices;
        }
    }
}