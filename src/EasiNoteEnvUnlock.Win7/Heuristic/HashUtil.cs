using System;
using System.Security.Cryptography;
using System.Text;

namespace EasiNoteEnvUnlock.Win7
{
    public static class HashUtil
    {
        public static string Sha256Hex(byte[] data)
        {
            using (var sha = SHA256.Create())
                return ToHex(sha.ComputeHash(data));
        }

        public static string ToHex(byte[] data)
        {
            var sb = new StringBuilder(data.Length * 2);
            for (int i = 0; i < data.Length; i++) sb.Append(data[i].ToString("x2"));
            return sb.ToString();
        }
    }
}
