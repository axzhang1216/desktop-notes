using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace DesktopNotes {
    public static class StartupRegistration {
        public const string RunSubKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string ValueName="ZoeyDesktopNotes";
        // 允许测试把注册表路径和程序路径指向临时位置，避免改动本机真实开机自启项。
        public static string ActiveSubKey=RunSubKey;
        public static string ActiveExecutable;

        public static string CurrentExecutable() {
            if(!string.IsNullOrWhiteSpace(ActiveExecutable)) return Path.GetFullPath(ActiveExecutable.Trim());
            try {
                string mainModule=Process.GetCurrentProcess().MainModule.FileName;
                if(!string.IsNullOrWhiteSpace(mainModule)) return Path.GetFullPath(mainModule);
            } catch(Exception) { }
            Assembly entry=Assembly.GetEntryAssembly()??typeof(StartupRegistration).Assembly;
            return Path.GetFullPath(entry.Location);
        }

        public static string FormatCommand(string executablePath) {
            if(string.IsNullOrWhiteSpace(executablePath)) throw new ArgumentException("程序路径不能为空。");
            return "\""+Path.GetFullPath(executablePath.Trim())+"\"";
        }

        public static string ExtractExecutablePath(string command) {
            string text=(command??"").Trim();
            if(text.Length==0) return null;
            if(text[0]=='"') {
                int end=text.IndexOf('"',1);
                if(end>1) return text.Substring(1,end-1).Trim();
                return text.Trim('"').Trim();
            }
            int exeIndex=text.IndexOf(".exe",StringComparison.OrdinalIgnoreCase);
            if(exeIndex>0) return text.Substring(0,exeIndex+4).Trim();
            int space=text.IndexOf(' ');
            return (space>0?text.Substring(0,space):text).Trim();
        }

        public static string ReadRegisteredPath(string subKey=null) {
            string keyPath=string.IsNullOrWhiteSpace(subKey)?ActiveSubKey:subKey;
            try {
                using(RegistryKey key=Registry.CurrentUser.OpenSubKey(keyPath,false)) {
                    if(key==null) return null;
                    string raw=key.GetValue(ValueName) as string;
                    return ExtractExecutablePath(raw);
                }
            } catch(Exception) { return null; }
        }

        public static bool IsEnabled(string executablePath=null,string subKey=null) {
            string registered=ReadRegisteredPath(subKey);
            if(string.IsNullOrWhiteSpace(registered)) return false;
            string expected=string.IsNullOrWhiteSpace(executablePath)?CurrentExecutable():executablePath.Trim();
            try {
                return string.Equals(Path.GetFullPath(registered),Path.GetFullPath(expected),StringComparison.OrdinalIgnoreCase);
            } catch(Exception) {
                return string.Equals(registered.Trim(),expected.Trim(),StringComparison.OrdinalIgnoreCase);
            }
        }

        public static void SetEnabled(bool enabled,string executablePath=null,string subKey=null) {
            string keyPath=string.IsNullOrWhiteSpace(subKey)?ActiveSubKey:subKey;
            if(enabled) {
                string target=string.IsNullOrWhiteSpace(executablePath)?CurrentExecutable():executablePath.Trim();
                using(RegistryKey key=Registry.CurrentUser.CreateSubKey(keyPath)) {
                    if(key==null) throw new InvalidOperationException("无法打开当前用户的开机启动注册表项。");
                    key.SetValue(ValueName,FormatCommand(target),RegistryValueKind.String);
                }
            } else {
                using(RegistryKey key=Registry.CurrentUser.OpenSubKey(keyPath,true)) {
                    if(key!=null) key.DeleteValue(ValueName,false);
                }
            }
        }
    }
}
