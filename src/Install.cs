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
    /// common desktop, and a start entry in HKLM\...\Run. These need administrator rights.
    /// A normal process asks for them with UAC and runs "--install shortcut|autostart".
    /// </summary>
    public static class Install
    {
        public const string RunValueName = "Dopomoha";
        public const string ShortcutArg = "shortcut", AutostartArg = "autostart";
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

        // ---------- Actions (need administrator rights) ----------

        /// <summary>Runs one setup action in this process. Returns false on failure.</summary>
        public static bool Run(string what, string helperAddress)
        {
            if (!IsElevated) return false;
            try
            {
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
            if (IsElevated) return Task.Run(() => (bool?)Run(what, address));
            var args = "--install " + what;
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
