using System;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Dopomoha
{
    public sealed class SecurityException : Exception
    {
        public SecurityException(string message) : base(message) { }
    }

    /// <summary>Big-endian conversions and small crypto helpers.</summary>
    public static class CryptoUtil
    {
        private static readonly RandomNumberGenerator Rng = new RNGCryptoServiceProvider();

        public static byte[] RandomBytes(int count)
        {
            var b = new byte[count];
            lock (Rng) Rng.GetBytes(b);
            return b;
        }

        public static BigInteger FromBigEndian(byte[] data, int offset, int length)
        {
            var le = new byte[length + 1]; // extra zero byte keeps the value positive
            for (int i = 0; i < length; i++) le[i] = data[offset + length - 1 - i];
            return new BigInteger(le);
        }

        public static byte[] ToBigEndian(BigInteger value, int length)
        {
            if (value.Sign < 0) throw new ArgumentOutOfRangeException(nameof(value));
            var le = value.ToByteArray();
            int n = le.Length;
            while (n > 0 && le[n - 1] == 0) n--;
            if (n > length) throw new ArgumentOutOfRangeException(nameof(value));
            var be = new byte[length];
            for (int i = 0; i < n; i++) be[length - 1 - i] = le[i];
            return be;
        }

        public static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        public static byte[] Concat(params byte[][] parts)
        {
            int len = 0;
            foreach (var p in parts) len += p.Length;
            var r = new byte[len];
            int o = 0;
            foreach (var p in parts) { Buffer.BlockCopy(p, 0, r, o, p.Length); o += p.Length; }
            return r;
        }

        public static byte[] Slice(byte[] data, int offset, int length)
        {
            var r = new byte[length];
            Buffer.BlockCopy(data, offset, r, 0, length);
            return r;
        }

        public static byte[] Hmac(byte[] key, byte[] data)
        {
            using (var h = new HMACSHA256(key)) return h.ComputeHash(data);
        }

        public static byte[] Hmac(byte[] key, string label) => Hmac(key, Encoding.ASCII.GetBytes(label));
    }

    /// <summary>
    /// SPAKE2 (RFC 9382 construction) over the 2048-bit MODP group of RFC 3526.
    /// Both sides know a short one-time code. An attacker gets one guess per attempt
    /// and cannot test codes offline. The parent is side A and the helper is side B.
    /// </summary>
    public sealed class Spake2
    {
        public const int ElementSize = 256;

        private const string PrimeHex =
            "FFFFFFFFFFFFFFFFC90FDAA22168C234C4C6628B80DC1CD1" +
            "29024E088A67CC74020BBEA63B139B22514A08798E3404DD" +
            "EF9519B3CD3A431B302B0A6DF25F14374FE1356D6D51C245" +
            "E485B576625E7EC6F44C42E9A637ED6B0BFF5CB6F406B7ED" +
            "EE386BFB5A899FA5AE9F24117C4B1FE649286651ECE45B3D" +
            "C2007CB8A163BF0598DA48361C55D39A69163FA8FD24CF5F" +
            "83655D23DCA3AD961C62F356208552BB9ED529077096966D" +
            "670C354E4ABC9804F1746C08CA18217C32905E462E36CE3B" +
            "E39E772C180E86039B2783A2EC07A28FB5C55DF06F4C52C9" +
            "DE2BCBF6955817183995497CEA956AE515D2261898FA0510" +
            "15728E5A8AACAA68FFFFFFFFFFFFFFFF";

        public static readonly BigInteger P = BigInteger.Parse("0" + PrimeHex, NumberStyles.HexNumber);
        public static readonly BigInteger Q = (P - 1) / 2;
        public static readonly BigInteger G = 2;
        public static readonly BigInteger M = HashToGroup("Dopomoha SPAKE2 point M");
        public static readonly BigInteger N = HashToGroup("Dopomoha SPAKE2 point N");

        private readonly bool isParent;
        private readonly BigInteger w;
        private readonly BigInteger x;
        private readonly byte[] wBytes;
        public byte[] OwnMessage { get; }

        public Spake2(bool isParent, string code)
        {
            this.isParent = isParent;
            w = CodeToScalar(code);
            wBytes = CryptoUtil.ToBigEndian(w, ElementSize);
            x = RandomScalar();
            // Exponent w + Q (same result, because M^Q = 1) has about the same length for every code.
            var blind = BigInteger.ModPow(isParent ? M : N, w + Q, P);
            var element = BigInteger.ModPow(G, x, P) * blind % P;
            OwnMessage = CryptoUtil.ToBigEndian(element, ElementSize);
        }

        /// <summary>Returns the shared 32-byte key. Throws if the peer element is invalid.</summary>
        public byte[] Finish(byte[] peerMessage)
        {
            if (peerMessage == null || peerMessage.Length != ElementSize) throw new SecurityException("bad element length");
            var peer = CryptoUtil.FromBigEndian(peerMessage, 0, ElementSize);
            if (!IsValidElement(peer)) throw new SecurityException("bad element");
            // Remove the peer's blinding: multiply by (other point)^(-w) = (other point)^(2q - w).
            // 2q - w keeps the exponent length about the same for every code.
            var unblind = BigInteger.ModPow(isParent ? N : M, 2 * Q - w, P);
            var z = BigInteger.ModPow(peer * unblind % P, x, P);
            if (z <= 1) throw new SecurityException("bad shared value");

            byte[] a = isParent ? OwnMessage : peerMessage;
            byte[] b = isParent ? peerMessage : OwnMessage;
            using (var sha = SHA256.Create())
            {
                var label = Encoding.ASCII.GetBytes("Dopomoha SPAKE2 v1");
                return sha.ComputeHash(CryptoUtil.Concat(label, a, b, CryptoUtil.ToBigEndian(z, ElementSize), wBytes));
            }
        }

        public static bool IsValidElement(BigInteger e) =>
            e > 1 && e < P - 1 && BigInteger.ModPow(e, Q, P).IsOne;

        public static BigInteger CodeToScalar(string code)
        {
            using (var sha = SHA512.Create())
            {
                var h = sha.ComputeHash(Encoding.UTF8.GetBytes("Dopomoha one-time code v1:" + code));
                return CryptoUtil.FromBigEndian(h, 0, h.Length) % Q;
            }
        }

        private static BigInteger RandomScalar()
        {
            var r = CryptoUtil.RandomBytes(ElementSize + 16);
            return CryptoUtil.FromBigEndian(r, 0, r.Length) % (Q - 1) + 1;
        }

        /// <summary>Maps a label to a group element with unknown discrete log (a square mod P).</summary>
        public static BigInteger HashToGroup(string label)
        {
            using (var sha = SHA512.Create())
            using (var ms = new MemoryStream())
            {
                for (int i = 0; i < 5; i++)
                {
                    var h = sha.ComputeHash(Encoding.ASCII.GetBytes(label + ":" + i));
                    ms.Write(h, 0, h.Length);
                }
                var bytes = ms.ToArray();
                var v = CryptoUtil.FromBigEndian(bytes, 0, bytes.Length) % P;
                var e = BigInteger.ModPow(v, 2, P);
                if (e <= 1) throw new InvalidOperationException("hash to group failed");
                return e;
            }
        }

        /// <summary>Six random digits, uniformly distributed.</summary>
        public static string NewCode()
        {
            while (true)
            {
                uint v = BitConverter.ToUInt32(CryptoUtil.RandomBytes(4), 0);
                if (v < 4294000000u) return (v % 1000000u).ToString("D6", CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Keeps only digits. Returns null if the result is not exactly 6 digits.</summary>
        public static string NormalizeCode(string typed)
        {
            if (typed == null) return null;
            var sb = new StringBuilder();
            foreach (char c in typed) if (c >= '0' && c <= '9') sb.Append(c);
            return sb.Length == 6 ? sb.ToString() : null;
        }
    }

    /// <summary>Keys derived from the SPAKE2 result.</summary>
    public sealed class SessionKeys
    {
        public byte[] ConfirmParent, ConfirmHelper, EncParentToHelper, MacParentToHelper, EncHelperToParent, MacHelperToParent;

        public static SessionKeys Derive(byte[] k) => new SessionKeys
        {
            ConfirmParent = CryptoUtil.Hmac(k, "confirm parent"),
            ConfirmHelper = CryptoUtil.Hmac(k, "confirm helper"),
            EncParentToHelper = CryptoUtil.Hmac(k, "enc parent->helper"),
            MacParentToHelper = CryptoUtil.Hmac(k, "mac parent->helper"),
            EncHelperToParent = CryptoUtil.Hmac(k, "enc helper->parent"),
            MacHelperToParent = CryptoUtil.Hmac(k, "mac helper->parent"),
        };

        public SecureChannel ParentChannel() => new SecureChannel(EncParentToHelper, MacParentToHelper, EncHelperToParent, MacHelperToParent);
        public SecureChannel HelperChannel() => new SecureChannel(EncHelperToParent, MacHelperToParent, EncParentToHelper, MacParentToHelper);
    }

    /// <summary>
    /// Record protection: AES-256-CBC, then HMAC-SHA256 over sequence number, IV and ciphertext.
    /// The sequence number blocks replay, reordering and dropped records.
    /// Seal is used by one thread only, and Open by one thread only.
    /// </summary>
    public sealed class SecureChannel
    {
        private const int IvSize = 16, MacSize = 32;
        private readonly byte[] sendEnc, sendMac, recvEnc, recvMac;
        private ulong sendSeq, recvSeq;

        public SecureChannel(byte[] sendEnc, byte[] sendMac, byte[] recvEnc, byte[] recvMac)
        {
            this.sendEnc = sendEnc; this.sendMac = sendMac; this.recvEnc = recvEnc; this.recvMac = recvMac;
        }

        public byte[] Seal(byte[] plain)
        {
            var iv = CryptoUtil.RandomBytes(IvSize);
            byte[] ct;
            using (var aes = new AesCryptoServiceProvider { Mode = CipherMode.CBC, Padding = PaddingMode.PKCS7 })
            using (var enc = aes.CreateEncryptor(sendEnc, iv))
                ct = enc.TransformFinalBlock(plain, 0, plain.Length);
            var mac = Mac(sendMac, sendSeq, iv, ct);
            sendSeq++;
            return CryptoUtil.Concat(iv, ct, mac);
        }

        public byte[] Open(byte[] record)
        {
            if (record == null || record.Length < IvSize + 16 + MacSize || (record.Length - IvSize - MacSize) % 16 != 0)
                throw new SecurityException("bad record size");
            var iv = CryptoUtil.Slice(record, 0, IvSize);
            var ct = CryptoUtil.Slice(record, IvSize, record.Length - IvSize - MacSize);
            var mac = CryptoUtil.Slice(record, record.Length - MacSize, MacSize);
            if (!CryptoUtil.FixedTimeEquals(mac, Mac(recvMac, recvSeq, iv, ct)))
                throw new SecurityException("bad record mac");
            recvSeq++;
            using (var aes = new AesCryptoServiceProvider { Mode = CipherMode.CBC, Padding = PaddingMode.PKCS7 })
            using (var dec = aes.CreateDecryptor(recvEnc, iv))
                return dec.TransformFinalBlock(ct, 0, ct.Length);
        }

        private static byte[] Mac(byte[] key, ulong seq, byte[] iv, byte[] ct)
        {
            var seqBytes = new byte[8];
            for (int i = 0; i < 8; i++) seqBytes[i] = (byte)(seq >> (56 - 8 * i));
            return CryptoUtil.Hmac(key, CryptoUtil.Concat(seqBytes, iv, ct));
        }
    }
}
