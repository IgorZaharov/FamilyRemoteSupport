using System;
using System.Globalization;
using Microsoft.Win32;

namespace Dopomoha
{
    /// <summary>
    /// Settings live in the registry (HKCU\Software\Dopomoha), so the app needs no extra files.
    /// The helper's address can also be in HKLM\Software\Dopomoha, for all users of the PC.
    /// </summary>
    public static class AppSettings
    {
        public const int DefaultPort = 47821;
        private const string KeyPath = @"Software\Dopomoha";

        private static string Get(string name)
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(KeyPath)) return k?.GetValue(name) as string; }
            catch (Exception) { return null; }
        }

        private static void Set(string name, string value)
        {
            try { using (var k = Registry.CurrentUser.CreateSubKey(KeyPath)) k.SetValue(name, value ?? ""); }
            catch (Exception) { }
        }

        /// <summary>The user's own address first, then the address set up for all users.</summary>
        public static string HelperAddress
        {
            get
            {
                var v = Get("HelperAddress");
                return string.IsNullOrWhiteSpace(v) ? MachineHelperAddress : v;
            }
            set => Set("HelperAddress", value);
        }

        /// <summary>The address for all users. Writing it needs administrator rights.</summary>
        public static string MachineHelperAddress
        {
            get
            {
                try
                {
                    using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (var k = hklm.OpenSubKey(KeyPath))
                        return k?.GetValue("HelperAddress") as string ?? "";
                }
                catch (Exception) { return ""; }
            }
            set
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = hklm.CreateSubKey(KeyPath))
                    k.SetValue("HelperAddress", value ?? "");
            }
        }

        public static int ListenPort
        {
            get => int.TryParse(Get("ListenPort"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) && p > 0 && p < 65536 ? p : DefaultPort;
            set => Set("ListenPort", value.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Accepts "host", "host:port", "[ipv6]:port" and "ipv6". The default port is 47821.</summary>
        public static bool TryParseAddress(string text, out string host, out int port)
        {
            host = null; port = DefaultPort;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var s = text.Trim();
            int scheme = s.IndexOf("://", StringComparison.Ordinal);
            if (scheme >= 0) s = s.Substring(scheme + 3);
            s = s.TrimEnd('/');
            string portText = null;
            if (s.StartsWith("[", StringComparison.Ordinal))
            {
                int end = s.IndexOf(']');
                if (end < 0) return false;
                host = s.Substring(1, end - 1);
                var rest = s.Substring(end + 1);
                if (rest.Length > 0)
                {
                    if (!rest.StartsWith(":", StringComparison.Ordinal)) return false;
                    portText = rest.Substring(1);
                }
            }
            else
            {
                int colons = 0;
                foreach (char c in s) if (c == ':') colons++;
                if (colons == 1)
                {
                    int i = s.IndexOf(':');
                    host = s.Substring(0, i);
                    portText = s.Substring(i + 1);
                }
                else host = s;
            }
            if (string.IsNullOrEmpty(host) || host.IndexOfAny(new[] { ' ', '\t', '/', '\\' }) >= 0) return false;
            if (portText != null)
            {
                if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535)
                    return false;
            }
            return true;
        }
    }
}
