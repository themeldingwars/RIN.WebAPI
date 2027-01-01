namespace RIN.WebAPI.Models.Config
{
    public class TwoStepSettings
    {
        public const string NAME = "TwoStep";

        private const int MIN_KEY_LENGTH = 32;

        // Encrypts the authenticator secrets and PC cookies in the database, so a copy of the database alone can't make codes.
        // Two-step can't be set up while this is empty. Changing or losing it breaks every setup made with it.
        public string Key { get; set; } = string.Empty;

        // The server's name in the player's authenticator app
        public string Issuer { get; set; } = "Firefall";

        public static void Register(IServiceCollection services, IConfiguration configuration)
        {
            services.AddOptions<TwoStepSettings>()
                    .Bind(configuration.GetSection(NAME))
                    .Validate(s => s.Key.Length == 0 || s.Key.Length >= MIN_KEY_LENGTH, $"{NAME}:{nameof(Key)} has to be a random text of at least {MIN_KEY_LENGTH} characters.")
                    .Validate(s => !string.IsNullOrWhiteSpace(s.Issuer), $"{NAME}:{nameof(Issuer)} can't be empty.")
                    .ValidateOnStart();
        }
    }
}
