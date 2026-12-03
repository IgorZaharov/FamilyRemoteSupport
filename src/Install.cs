using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Dopomoha
{
    /// <summary>
    /// Setup for all users of the PC: a copy of the app in Program Files, a shortcut on the
    /// common desktop, a start entry in HKLM\...\Run, and an inbound firewall rule for the
    /// listen port in all network profiles. These need administrator rights. A normal process
    /// asks for them with UAC and runs "--install shortcut|autostart|firewall".
    /// </summary>
    public static class Install
    {
        public const string RunValueName = "Dopomoha";
        public const string ShortcutArg = "shortcut", AutostartArg = "autostart", FirewallArg = "firewall";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Dopomoha");
        public static string InstalledExe => Path.Combine(InstallDir, "Dopomoha.exe");
        public static string ShortcutPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), T.AppName + ".lnk");
        public static string AutostartCommand => "\"" + InstalledExe + "\" --minimized";

        public static bool IsElevated
        {
            get
            {
                try { using (var id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); }
                catch (Exception) { return false; }
            }
        }

        public static bool SamePath(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
            catch (Exception) { return false; }
        }

        // ---------- State ----------

        public static bool ShortcutPresent
        {
            get
            {
                try { return File.Exists(InstalledExe) && File.Exists(ShortcutPath) && SamePath(ReadShortcutTarget(ShortcutPath), InstalledExe); }
                catch (Exception) { return false; }
            }
        }

        public static bool AutostartPresent
        {
            get
            {
                try
                {
                    using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (var k = hklm.OpenSubKey(RunKey))
                        return File.Exists(InstalledExe) && string.Equals(k?.GetValue(RunValueName) as string, AutostartCommand, StringComparison.OrdinalIgnoreCase);
                }
                catch (Exception) { return false; }
            }
        }

        // ---------- Firewall (Windows Firewall COM API, HNetCfg.FwPolicy2) ----------

        private const int TcpProtocol = 6, DirectionIn = 1, ActionBlock = 0, ActionAllow = 1, AllProfiles = 0x7FFFFFFF;
        private const int DomainPrivatePublic = 1 | 2 | 4;

        /// <summary>Values of INetFwPolicy2.LocalPolicyModifyState.</summary>
        public enum FirewallModifyState { Ok = 0, PolicyOverride = 1, InboundBlocked = 2 }

        /// <summary>
        /// Ok: local rules take effect. PolicyOverride: a policy (Group Policy or device
        /// management) makes Windows ignore local rules, so only policy rules count.
        /// InboundBlocked: "Block all incoming connections" is on, and no allow rule counts.
        /// </summary>
        public static FirewallModifyState FirewallState
        {
            get
            {
                object policy = null;
                try
                {
                    policy = Activator.CreateInstance(System.Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
                    return (FirewallModifyState)(int)Get(policy, "LocalPolicyModifyState");
                }
                catch (Exception) { return FirewallModifyState.Ok; }
                finally { Release(policy); }
            }
        }

        /// <summary>
        /// True if an inbound allow rule for the port takes effect in all three network profiles.
        /// Normally this is our local rule, and no inbound rule may block this app (a block rule
        /// wins over any allow rule). If a policy overrides local rules, only a policy rule counts.
        /// </summary>
        public static bool FirewallPresent(int port)
        {
            switch (FirewallState)
            {
                case FirewallModifyState.InboundBlocked: return false;
                case FirewallModifyState.PolicyOverride: return PolicyRulePresent(port, ReadPolicyRules());
            }
            object policy = null, rules = null, rule = null;
            try
            {
                policy = Activator.CreateInstance(System.Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
                rules = Get(policy, "Rules");
                try { rule = Call(rules, "Item", T.FirewallRuleName(port)); }
                catch (TargetInvocationException) { return false; } // no rule with this name
                if (BlockRuleNames(rules).Count > 0) return false;
                return (bool)Get(rule, "Enabled")
                    && (int)Get(rule, "Direction") == DirectionIn
                    && (int)Get(rule, "Action") == ActionAllow
                    && (int)Get(rule, "Protocol") == TcpProtocol
                    && (Get(rule, "LocalPorts") as string) == port.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    && ((int)Get(rule, "Profiles") & DomainPrivatePublic) == DomainPrivatePublic;
            }
            catch (Exception) { return false; }
            finally { Release(rule); Release(rules); Release(policy); }
        }

        /// <summary>
        /// Exe names of this app. Windows names the rules that it makes after the exe, and the
        /// README suggests the Ukrainian name as one option.
        /// </summary>
        private static bool IsAppExe(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string name;
            try { name = Path.GetFileName(path.Trim().Trim('"')); }
            catch (ArgumentException) { return false; }
            return name.Equals("Dopomoha.exe", StringComparison.OrdinalIgnoreCase)
                || name.Equals(T.AppName + ".exe", StringComparison.OrdinalIgnoreCase)
                || name.Equals(Path.GetFileName(Application.ExecutablePath), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Names of enabled inbound rules that block this app. Windows makes such rules when a
        /// user clicks "Cancel" in its "allow access" prompt.
        /// </summary>
        private static System.Collections.Generic.List<string> BlockRuleNames(object rules)
        {
            var names = new System.Collections.Generic.List<string>();
            foreach (object r in (System.Collections.IEnumerable)rules)
            {
                try
                {
                    if (IsAppExe(Get(r, "ApplicationName") as string)
                        && (int)Get(r, "Direction") == DirectionIn
                        && (int)Get(r, "Action") == ActionBlock
                        && (bool)Get(r, "Enabled"))
                        names.Add((string)Get(r, "Name"));
                }
                finally { Release(r); }
            }
            return names;
        }

        /// <summary>
        /// Removes inbound rules that block this app, then replaces our rule with one inbound
        /// TCP rule for the port in all network profiles.
        /// </summary>
        private static void AddFirewallRule(int port)
        {
            object policy = null, rules = null, rule = null;
            try
            {
                policy = Activator.CreateInstance(System.Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
                rules = Get(policy, "Rules");
                foreach (var name in BlockRuleNames(rules)) Call(rules, "Remove", name);
                Call(rules, "Remove", T.FirewallRuleName(port)); // no error if it does not exist
                rule = Activator.CreateInstance(System.Type.GetTypeFromProgID("HNetCfg.FWRule"));
                Set(rule, "Name", T.FirewallRuleName(port));
                Set(rule, "Description", T.FirewallRuleDescription);
                Set(rule, "Protocol", TcpProtocol);
                Set(rule, "LocalPorts", port.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Set(rule, "Direction", DirectionIn);
                Set(rule, "Action", ActionAllow);
                Set(rule, "Profiles", AllProfiles);
                Set(rule, "Enabled", true);
                Call(rules, "Add", rule);
            }
            finally { Release(rule); Release(rules); Release(policy); }
        }

        // ---------- Firewall rules from a policy ----------

        /// <summary>
        /// Where Windows keeps the rules that Group Policy (including the local Group Policy)
        /// and device management apply. Each value is one rule, for example
        /// "v2.30|Action=Allow|Active=TRUE|Dir=In|Protocol=6|LPort=47821|Name=...|".
        /// </summary>
        private static readonly string[] PolicyRuleKeys =
        {
            @"SOFTWARE\Policies\Microsoft\WindowsFirewall\FirewallRules",
            @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\Mdm\FirewallRules",
        };

        private static System.Collections.Generic.List<string> ReadPolicyRules()
        {
            var list = new System.Collections.Generic.List<string>();
            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    foreach (var path in PolicyRuleKeys)
                        using (var k = hklm.OpenSubKey(path))
                            if (k != null)
                                foreach (var name in k.GetValueNames())
                                    if (k.GetValue(name) is string v) list.Add(v);
            }
            catch (Exception) { }
            return list;
        }

        /// <summary>
        /// True if one of the rules allows inbound TCP connections to the port in all three
        /// network profiles, for any program or for this app, from any address.
        /// </summary>
        public static bool PolicyRulePresent(int port, System.Collections.Generic.IEnumerable<string> rules)
        {
            foreach (var text in rules)
            {
                var fields = new System.Collections.Generic.List<(string key, string value)>();
                foreach (var part in (text ?? "").Split('|'))
                {
                    int eq = part.IndexOf('=');
                    if (eq > 0) fields.Add((part.Substring(0, eq), part.Substring(eq + 1)));
                }
                string One(string key) { foreach (var f in fields) if (f.key.Equals(key, StringComparison.OrdinalIgnoreCase)) return f.value; return null; }
                System.Collections.Generic.IEnumerable<string> All(string key) { foreach (var f in fields) if (f.key.Equals(key, StringComparison.OrdinalIgnoreCase)) yield return f.value; }

                if (!"Allow".Equals(One("Action"), StringComparison.OrdinalIgnoreCase)) continue;
                if (!"TRUE".Equals(One("Active"), StringComparison.OrdinalIgnoreCase)) continue;
                if (!"In".Equals(One("Dir"), StringComparison.OrdinalIgnoreCase)) continue;
                var protocol = One("Protocol");
                if (protocol != null && protocol != "6") continue;
                var app = One("App");
                if (app != null && !IsAppExe(app)) continue;
                bool restricted = false;
                foreach (var key in new[] { "Svc", "RA4", "RA6", "LA4", "LA6", "IF", "IFType", "Security", "RUAuth", "RMauth" })
                    if (One(key) != null) restricted = true;
                if (restricted) continue;

                var profiles = new System.Collections.Generic.List<string>(All("Profile"));
                if (profiles.Count > 0 && !(profiles.Contains("Domain") && profiles.Contains("Private") && profiles.Contains("Public"))) continue;

                var ports = new System.Collections.Generic.List<string>(All("LPort"));
                if (ports.Count == 0 || ports.Exists(p => PortMatches(p, port))) return true;
            }
            return false;
        }

        private static bool PortMatches(string spec, int port)
        {
            foreach (var item in spec.Split(','))
            {
                var range = item.Trim().Split('-');
                if (range.Length == 1 && int.TryParse(range[0], out var single) && single == port) return true;
                if (range.Length == 2 && int.TryParse(range[0], out var from) && int.TryParse(range[1], out var to) && from <= port && port <= to) return true;
            }
            return false;
        }

        /// <summary>
        /// Puts our rule into the local Group Policy store and applies the policy. The firewall
        /// COM API cannot write there, so this runs the NetSecurity cmdlets in PowerShell.
        /// The script goes as -EncodedCommand (UTF-16), so the Ukrainian rule name stays intact.
        /// </summary>
        private static bool AddPolicyRule(int port)
        {
            var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(PolicyRuleScript(port)));
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded)
            { UseShellExecute = false, CreateNoWindow = true };
            using (var p = Process.Start(info))
            {
                if (!p.WaitForExit(180000)) { try { p.Kill(); } catch { } return false; }
                return p.ExitCode == 0;
            }
        }

        /// <summary>The PowerShell script for <see cref="AddPolicyRule"/>. Exit code 0 on success.</summary>
        public static string PolicyRuleScript(int port)
        {
            string Quote(string v) => "'" + v.Replace("'", "''") + "'";
            return
                "$ErrorActionPreference = 'Stop'\n" +
                "try {\n" +
                "  $name = " + Quote(T.FirewallRuleName(port)) + "\n" +
                "  Get-NetFirewallRule -PolicyStore localhost -ErrorAction SilentlyContinue | Where-Object DisplayName -eq $name | Remove-NetFirewallRule\n" +
                "  New-NetFirewallRule -PolicyStore localhost -DisplayName $name -Description " + Quote(T.FirewallRuleDescription) +
                " -Direction Inbound -Protocol TCP -LocalPort " + port.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                " -Action Allow -Profile Any | Out-Null\n" +
                "  & \"$env:SystemRoot\\System32\\gpupdate.exe\" /target:computer /force | Out-Null\n" +
                "  exit 0\n" +
                "} catch { exit 1 }\n";
        }

        private static object Get(object o, string name) => o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, null);
        private static void Set(object o, string name, object value) => o.GetType().InvokeMember(name, BindingFlags.SetProperty, null, o, new[] { value });
        private static object Call(object o, string name, params object[] args) => o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, args);

        // ---------- Actions (need administrator rights) ----------

        /// <summary>Runs one setup action in this process. Returns false on failure.</summary>
        public static bool Run(string what, string helperAddress, int port)
        {
            if (!IsElevated) return false;
            try
            {
                if (what == FirewallArg)
                {
                    // Each press makes the rules again from scratch: the local rule and the rule in the
                    // local Group Policy store. A policy or a tool may have changed or removed them.
                    AddFirewallRule(port);
                    AddPolicyRule(port);
                    return FirewallPresent(port);
                }
                CopyToProgramFiles();
                if (!string.IsNullOrWhiteSpace(helperAddress) && AppSettings.TryParseAddress(helperAddress, out _, out _))
                    AppSettings.MachineHelperAddress = helperAddress.Trim();
                switch (what)
                {
                    case ShortcutArg: CreateShortcut(ShortcutPath, InstalledExe); return ShortcutPresent;
                    case AutostartArg:
                        using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                        using (var k = hklm.CreateSubKey(RunKey))
                            k.SetValue(RunValueName, AutostartCommand, RegistryValueKind.String);
                        return AutostartPresent;
                }
            }
            catch (Exception) { }
            return false;
        }

        /// <summary>
        /// Other users cannot start a file in this user's profile, so shortcut and start entry
        /// point to a copy in Program Files. If that copy is running, it stays as it is.
        /// </summary>
        private static void CopyToProgramFiles()
        {
            var source = Application.ExecutablePath;
            if (SamePath(source, InstalledExe)) return;
            Directory.CreateDirectory(InstallDir);
            try { File.Copy(source, InstalledExe, true); }
            catch (IOException) when (File.Exists(InstalledExe)) { }
        }

        /// <summary>Starts this app with administrator rights (UAC). Null means that the user said no.</summary>
        public static bool? StartElevated(string arguments, bool wait)
        {
            try
            {
                var info = new ProcessStartInfo(Application.ExecutablePath, arguments) { UseShellExecute = true, Verb = "runas" };
                using (var p = Process.Start(info))
                {
                    if (!wait) return true;
                    p.WaitForExit();
                    return p.ExitCode == 0;
                }
            }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return null; } // ERROR_CANCELLED
            catch (Exception) { return false; }
        }

        /// <summary>Runs one setup action: in this process if it has the rights, otherwise in an elevated copy.</summary>
        public static Task<bool?> RunAsync(string what)
        {
            var address = AppSettings.HelperAddress;
            int port = AppSettings.ListenPort;
            if (IsElevated) return Task.Run(() => (bool?)Run(what, address, port));
            var args = "--install " + what + " --port " + port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (AppSettings.TryParseAddress(address, out _, out _)) args += " --address \"" + address.Trim() + "\"";
            return Task.Run(() => StartElevated(args, true));
        }

        // ---------- Shortcut through the Windows Script Host COM object ----------

        private static string ReadShortcutTarget(string path)
        {
            object shell = null, link = null;
            try
            {
                shell = Activator.CreateInstance(System.Type.GetTypeFromProgID("WScript.Shell"));
                link = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
                return link.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, link, null) as string;
            }
            finally { Release(link); Release(shell); }
        }

        private static void CreateShortcut(string path, string target)
        {
            object shell = null, link = null;
            try
            {
                shell = Activator.CreateInstance(System.Type.GetTypeFromProgID("WScript.Shell"));
                link = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
                var lt = link.GetType();
                lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { target });
                lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { Path.GetDirectoryName(target) });
                lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, link, new object[] { target + ",0" });
                lt.InvokeMember("Description", BindingFlags.SetProperty, null, link, new object[] { T.ParentTitle });
                lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
            }
            finally { Release(link); Release(shell); }
        }

        private static void Release(object o)
        {
            if (o != null && Marshal.IsComObject(o)) Marshal.FinalReleaseComObject(o);
        }
    }
}
