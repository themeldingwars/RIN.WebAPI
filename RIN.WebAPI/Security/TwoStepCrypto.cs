using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using RIN.Core.DB;
using RIN.WebAPI.Models.Config;

namespace RIN.WebAPI.Security
{
    /// <summary>
    /// Everything that needs <see cref="TwoStepSettings.Key"/>. Each use has its own key made from it. Encrypted values are
    /// AES-GCM, stored as the nonce, the ciphertext and the tag.
    /// </summary>
    public sealed class TwoStepCrypto
    {
        private const int NONCE_SIZE = 12;
        private const int TAG_SIZE   = 16;

        private readonly byte[]? Key;

        public TwoStepCrypto(IOptions<TwoStepSettings> settings)
        {
            var key = settings.Value.Key;
            Key = key.Length == 0 ? null : Encoding.UTF8.GetBytes(key);
        }

        public byte[] Encrypt(string text)
        {
            var plain  = Encoding.UTF8.GetBytes(text);
            var stored = new byte[NONCE_SIZE + plain.Length + TAG_SIZE];
            var nonce  = stored.AsSpan(0, NONCE_SIZE);
            RandomNumberGenerator.Fill(nonce);

            using var aes = new AesGcm(MakeKey("secrets"), TAG_SIZE);
            aes.Encrypt(nonce, plain, stored.AsSpan(NONCE_SIZE, plain.Length), stored.AsSpan(NONCE_SIZE + plain.Length));

            return stored;
        }

        /// <summary>Null when the value was changed or encrypted with another key.</summary>
        public string? Decrypt(byte[] stored)
        {
            var key    = MakeKey("secrets");
            var length = stored.Length - NONCE_SIZE - TAG_SIZE;
            if (length < 0)
                return null;

            try
            {
                var plain = new byte[length];
                using var aes = new AesGcm(key, TAG_SIZE);
                aes.Decrypt(stored.AsSpan(0, NONCE_SIZE), stored.AsSpan(NONCE_SIZE, length), stored.AsSpan(NONCE_SIZE + length), plain);

                return Encoding.UTF8.GetString(plain);
            }
            catch (CryptographicException)
            {
                return null;
            }
        }

        public byte[] HashBackupCode(string code) => HMACSHA256.HashData(MakeKey("backup-codes"), Encoding.UTF8.GetBytes(code));

        /// <summary>How the wrong tries name an address, so the database never holds the address itself.</summary>
        public string HashAddress(string address)
            => Convert.ToBase64String(HMACSHA256.HashData(MakeKey("addresses"), Encoding.UTF8.GetBytes(address)).AsSpan(0, 12));

        private byte[] MakeKey(string use)
        {
            if (Key == null)
                throw new TwoStepUnavailableException($"{TwoStepSettings.NAME}:{nameof(TwoStepSettings.Key)} is not set");

            return HMACSHA256.HashData(Key, Encoding.UTF8.GetBytes(use));
        }
    }
}
