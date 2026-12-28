using Microsoft.Win32;
using System;
using System.Reflection;

namespace Korovai {
    internal static class StartupEntry {
        const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "KorovaiDictation";
        internal static readonly string Command = "\"" + Assembly.GetExecutingAssembly().Location + "\"";

        internal static bool Enabled {
            get {
                try {
                    using (var key = Registry.CurrentUser.OpenSubKey(Run)) return Matches(key);
                } catch (UnauthorizedAccessException) {return false;}
                  catch (System.Security.SecurityException) {return false;}
            }
            set {
                using (var key = Registry.CurrentUser.CreateSubKey(Run)) Write(key, value);
            }
        }
        internal static bool Matches(RegistryKey key) {
            return key != null && string.Equals(key.GetValue(Name) as string,Command,StringComparison.OrdinalIgnoreCase);
        }
        internal static void Write(RegistryKey key, bool enable) {
            if (enable) key.SetValue(Name,Command,RegistryValueKind.String);
            else if (Matches(key)) key.DeleteValue(Name,false);
        }
    }
}
