using System;
using System.Security.Cryptography;
using System.Text;

namespace SchetiSalesConvertor.Web.Auth
{
    // Password hashing (PBKDF2-SHA256) and random tokens. Session cookies,
    // sign-in links and the API key are stored only as SHA-256 hashes, so a
    // copy of the database never yields a usable credential.
    public static class Secrets
    {
        private const int Iterations = 210000;
        private const int SaltBytes = 16;
        private const int HashBytes = 32;

        public static string HashPassword(string password)
        {
            byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
            byte[] hash = Rfc2898DeriveBytes.Pbkdf2(password ?? "", salt, Iterations, HashAlgorithmName.SHA256, HashBytes);
            return "pbkdf2-sha256$" + Iterations + "$" + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(hash);
        }

        public static bool VerifyPassword(string password, string stored)
        {
            if (string.IsNullOrEmpty(stored)) return false;
            var parts = stored.Split('$');
            if (parts.Length != 4 || parts[0] != "pbkdf2-sha256") return false;
            int iterations;
            if (!int.TryParse(parts[1], out iterations) || iterations < 1) return false;
            byte[] salt, expected;
            try
            {
                salt = Convert.FromBase64String(parts[2]);
                expected = Convert.FromBase64String(parts[3]);
            }
            catch (FormatException)
            {
                return false;
            }
            byte[] actual = Rfc2898DeriveBytes.Pbkdf2(password ?? "", salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }

        // A hash no password can match: accounts that sign in only through a
        // link from the AI Accounting platform.
        public static string UnusablePassword()
        {
            return "none$" + Token();
        }

        public static string Token(int bytes = 32)
        {
            return Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        public static string Sha256(string value)
        {
            byte[] h = SHA256.HashData(Encoding.UTF8.GetBytes(value ?? ""));
            return Convert.ToHexString(h).ToLowerInvariant();
        }

        public static bool SameHash(string a, string b)
        {
            if (a == null || b == null) return false;
            return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));
        }
    }
}
