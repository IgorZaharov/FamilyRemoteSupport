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

        private const int TcpProtocol = 6, DirectionIn = 1, ActionAllow = 1, AllProfiles = 0x7FFFFFFF;
        private const int DomainPrivatePublic = 1 | 2 | 4;

        /// <summary>True if the inbound rule for the port exists, is on, and covers all three network profiles.</summary>
        public static bool FirewallPresent(int port)
        {
            object policy = null, rules = null, rule = null;
            try
            {
                policy = Activator.CreateInstance(System.Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
                rules = Get(policy, "Rules");
                try { rule = Call(rules, "Item", T.FirewallRuleName(port)); }
                catch (TargetInvocationException) { return false; } // no rule with this name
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

        /// <summary>Replaces the rule with one inbound TCP rule for the port in all network profiles.</summary>
        private static void AddFirewallRule(int port)
        {
            object policy = null, rules = null, rule = null;
            try
            {
                policy = Activator.CreateInstance(System.Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
                rules = Get(policy, "Rules");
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
                    AddFirewallRule(port);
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
