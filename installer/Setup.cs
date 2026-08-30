using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("练习批改统计安装程序")]
[assembly: AssemblyProduct("练习批改统计")]
[assembly: AssemblyCompany("ExerciseMarkAnalyzer")]
[assembly: AssemblyCopyright("Copyright © 2026")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace ExerciseMarkAnalyzer.Installer
{
    internal static class Program
    {
        private const string ProductName = "练习批改统计";
        private const string ApplicationFileName = "练习批改统计.exe";
        private const string UninstallerFileName = "卸载练习批改统计.exe";
        private const string PayloadResourceName =
            "ExerciseMarkAnalyzer.Payload.ExerciseMarkAnalyzer.exe";
        private const string UninstallRegistryPath =
            @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ExerciseMarkAnalyzer";

        private static readonly string InstallDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            ProductName);

        private static readonly string DataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ExerciseMarkAnalyzer");

        [STAThread]
        private static int Main(string[] args)
        {
            bool silent = HasArgument(args, "/s", "/silent", "/quiet", "/verysilent",
                "--silent", "--quiet");
            bool uninstall = HasArgument(args, "/uninstall", "--uninstall");

            try
            {
                if (uninstall)
                {
                    return RunUninstall(args, silent);
                }

                return RunInstall(args, silent);
            }
            catch (Exception exception)
            {
                if (!silent)
                {
                    MessageBox.Show(
                        (uninstall ? "卸载" : "安装") + "未能完成。\r\n\r\n" +
                        exception.Message,
                        ProductName,
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
                return 1;
            }
        }

        private static int RunInstall(string[] args, bool silent)
        {
            bool launchRequested = HasArgument(args, "/launch", "--launch");
            bool launch = !HasArgument(args, "/nolaunch", "--no-launch") &&
                (!silent || launchRequested);
            string applicationPath = Path.Combine(
                InstallDirectory,
                ApplicationFileName);
            string uninstallerPath = Path.Combine(
                InstallDirectory,
                UninstallerFileName);

            if (!silent)
            {
                DialogResult answer = MessageBox.Show(
                    "将把“" + ProductName + "”安装到：\r\n\r\n" +
                    InstallDirectory + "\r\n\r\n" +
                    "软件完全在本机运行，不上传学生数据。\r\n" +
                    "以后卸载软件时，模板、批次和人工校正数据会保留在：\r\n" +
                    DataDirectory + "\r\n\r\n" +
                    "是否继续？",
                    ProductName + "安装程序",
                    MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Information);
                if (answer != DialogResult.OK)
                {
                    return 2;
                }
            }

            Directory.CreateDirectory(InstallDirectory);
            Directory.CreateDirectory(DataDirectory);

            string temporaryApplication = Path.Combine(
                InstallDirectory,
                ApplicationFileName + ".installing");
            WriteEmbeddedApplication(temporaryApplication);
            ReplaceFile(temporaryApplication, applicationPath);

            string currentExecutable = Assembly.GetExecutingAssembly().Location;
            if (!PathsEqual(currentExecutable, uninstallerPath))
            {
                File.Copy(currentExecutable, uninstallerPath, true);
            }

            WriteInstallNote();
            CreateShortcuts(applicationPath, uninstallerPath);
            WriteUninstallRegistration(applicationPath, uninstallerPath);

            if (!silent)
            {
                MessageBox.Show(
                    "安装完成。\r\n\r\n" +
                    "已创建桌面和开始菜单快捷方式。\r\n" +
                    "所有业务数据只保存在本机。",
                    ProductName,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }

            if (launch)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = applicationPath,
                    WorkingDirectory = InstallDirectory,
                    UseShellExecute = true
                });
            }
            return 0;
        }

        private static int RunUninstall(string[] args, bool silent)
        {
            bool detached = HasArgument(args, "/detached", "--detached");
            string currentExecutable = Assembly.GetExecutingAssembly().Location;

            if (!detached && IsInsideDirectory(currentExecutable, InstallDirectory))
            {
                string temporaryUninstaller = Path.Combine(
                    Path.GetTempPath(),
                    "ExerciseMarkAnalyzer-Uninstall-" +
                    Guid.NewGuid().ToString("N") + ".exe");
                File.Copy(currentExecutable, temporaryUninstaller, true);

                string arguments = "/uninstall /detached /parent=" +
                    Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture);
                if (silent)
                {
                    arguments += " /silent";
                }
                Process.Start(new ProcessStartInfo
                {
                    FileName = temporaryUninstaller,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                return 0;
            }

            int parentId = ReadIntegerArgument(args, "/parent=");
            WaitForParent(parentId);

            if (!silent)
            {
                DialogResult answer = MessageBox.Show(
                    "将卸载“" + ProductName + "”。\r\n\r\n" +
                    "程序文件和快捷方式会被删除。\r\n" +
                    "教师数据不会删除，仍保留在：\r\n" +
                    DataDirectory + "\r\n\r\n" +
                    "是否继续？",
                    "卸载" + ProductName,
                    MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Warning);
                if (answer != DialogResult.OK)
                {
                    return 2;
                }
            }

            CloseRunningApplication();
            RemoveShortcuts();
            RemoveUninstallRegistration();

            DeleteKnownFile(Path.Combine(InstallDirectory, ApplicationFileName));
            DeleteKnownFile(Path.Combine(InstallDirectory, "安装说明.txt"));
            DeleteKnownFile(Path.Combine(InstallDirectory, UninstallerFileName));
            TryDeleteEmptyDirectory(InstallDirectory);

            if (!silent)
            {
                MessageBox.Show(
                    "软件已卸载。\r\n\r\n" +
                    "模板、批次和人工校正数据已按约定保留在：\r\n" +
                    DataDirectory,
                    ProductName,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }

            if (detached)
            {
                ScheduleTemporarySelfDelete(currentExecutable);
            }
            return 0;
        }

        private static void WriteEmbeddedApplication(string destinationPath)
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            using (Stream source = assembly.GetManifestResourceStream(PayloadResourceName))
            {
                if (source == null)
                {
                    throw new InvalidOperationException(
                        "安装包内未找到主程序资源，请重新下载完整安装包。");
                }

                using (FileStream destination = new FileStream(
                    destinationPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None))
                {
                    var buffer = new byte[64 * 1024];
                    int count;
                    while ((count = source.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        destination.Write(buffer, 0, count);
                    }
                    destination.Flush(true);
                }
            }

            var info = new FileInfo(destinationPath);
            if (info.Length < 1024)
            {
                throw new InvalidDataException("安装包内的主程序资源不完整。");
            }
        }

        private static void ReplaceFile(string temporaryPath, string destinationPath)
        {
            try
            {
                if (File.Exists(destinationPath))
                {
                    File.Replace(temporaryPath, destinationPath, null, true);
                }
                else
                {
                    File.Move(temporaryPath, destinationPath);
                }
            }
            catch (PlatformNotSupportedException)
            {
                File.Copy(temporaryPath, destinationPath, true);
                File.Delete(temporaryPath);
            }
            catch (IOException)
            {
                File.Copy(temporaryPath, destinationPath, true);
                File.Delete(temporaryPath);
            }
        }

        private static void WriteInstallNote()
        {
            File.WriteAllText(
                Path.Combine(InstallDirectory, "安装说明.txt"),
                ProductName + "\r\n\r\n" +
                "程序目录：" + InstallDirectory + "\r\n" +
                "教师数据：" + DataDirectory + "\r\n\r\n" +
                "卸载程序默认只移除程序文件，保留教师数据。\r\n" +
                "软件本地运行，不会把学生数据上传到云端。\r\n",
                new System.Text.UTF8Encoding(true));
        }

        private static void CreateShortcuts(
            string applicationPath,
            string uninstallerPath)
        {
            string desktopShortcut = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                ProductName + ".lnk");
            string startMenuDirectory = GetStartMenuDirectory();
            Directory.CreateDirectory(startMenuDirectory);

            CreateShortcut(
                desktopShortcut,
                applicationPath,
                String.Empty,
                InstallDirectory,
                ProductName + "（本地离线版）",
                applicationPath);
            CreateShortcut(
                Path.Combine(startMenuDirectory, ProductName + ".lnk"),
                applicationPath,
                String.Empty,
                InstallDirectory,
                ProductName + "（本地离线版）",
                applicationPath);
            CreateShortcut(
                Path.Combine(startMenuDirectory, "卸载" + ProductName + ".lnk"),
                uninstallerPath,
                "/uninstall",
                InstallDirectory,
                "卸载" + ProductName + "（保留教师数据）",
                uninstallerPath);
        }

        private static void CreateShortcut(
            string shortcutPath,
            string targetPath,
            string arguments,
            string workingDirectory,
            string description,
            string iconPath)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                throw new InvalidOperationException("Windows 快捷方式组件不可用。");
            }

            object shell = null;
            object shortcut = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember(
                    "CreateShortcut",
                    BindingFlags.InvokeMethod,
                    null,
                    shell,
                    new object[] { shortcutPath },
                    CultureInfo.InvariantCulture);
                SetComProperty(shortcut, "TargetPath", targetPath);
                SetComProperty(shortcut, "Arguments", arguments);
                SetComProperty(shortcut, "WorkingDirectory", workingDirectory);
                SetComProperty(shortcut, "Description", description);
                SetComProperty(shortcut, "IconLocation", iconPath + ",0");
                shortcut.GetType().InvokeMember(
                    "Save",
                    BindingFlags.InvokeMethod,
                    null,
                    shortcut,
                    null,
                    CultureInfo.InvariantCulture);
            }
            finally
            {
                if (shortcut != null && Marshal.IsComObject(shortcut))
                {
                    Marshal.FinalReleaseComObject(shortcut);
                }
                if (shell != null && Marshal.IsComObject(shell))
                {
                    Marshal.FinalReleaseComObject(shell);
                }
            }
        }

        private static void SetComProperty(object target, string name, object value)
        {
            target.GetType().InvokeMember(
                name,
                BindingFlags.SetProperty,
                null,
                target,
                new object[] { value },
                CultureInfo.InvariantCulture);
        }

        private static void WriteUninstallRegistration(
            string applicationPath,
            string uninstallerPath)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(
                UninstallRegistryPath,
                RegistryKeyPermissionCheck.ReadWriteSubTree))
            {
                if (key == null)
                {
                    throw new InvalidOperationException("无法写入当前用户的卸载信息。");
                }

                string quotedUninstaller = Quote(uninstallerPath);
                key.SetValue("DisplayName", ProductName, RegistryValueKind.String);
                key.SetValue("DisplayVersion", "1.0.0", RegistryValueKind.String);
                key.SetValue("Publisher", "ExerciseMarkAnalyzer", RegistryValueKind.String);
                key.SetValue("DisplayIcon", applicationPath + ",0", RegistryValueKind.String);
                key.SetValue("InstallLocation", InstallDirectory, RegistryValueKind.String);
                key.SetValue(
                    "UninstallString",
                    quotedUninstaller + " /uninstall",
                    RegistryValueKind.String);
                key.SetValue(
                    "QuietUninstallString",
                    quotedUninstaller + " /uninstall /silent",
                    RegistryValueKind.String);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                key.SetValue(
                    "EstimatedSize",
                    CalculateInstalledSizeInKilobytes(),
                    RegistryValueKind.DWord);
            }
        }

        private static int CalculateInstalledSizeInKilobytes()
        {
            long bytes = 0;
            if (Directory.Exists(InstallDirectory))
            {
                foreach (string file in Directory.GetFiles(InstallDirectory))
                {
                    bytes += new FileInfo(file).Length;
                }
            }
            return (int)Math.Min(Int32.MaxValue, Math.Max(1, (bytes + 1023) / 1024));
        }

        private static void CloseRunningApplication()
        {
            string expectedPath = Path.Combine(InstallDirectory, ApplicationFileName);
            foreach (Process process in Process.GetProcesses())
            {
                try
                {
                    if (process.Id == Process.GetCurrentProcess().Id)
                    {
                        continue;
                    }

                    string processPath = process.MainModule == null
                        ? String.Empty
                        : process.MainModule.FileName;
                    if (!PathsEqual(processPath, expectedPath))
                    {
                        continue;
                    }

                    if (process.CloseMainWindow())
                    {
                        process.WaitForExit(4000);
                    }
                    if (!process.HasExited)
                    {
                        process.Kill();
                        process.WaitForExit(4000);
                    }
                }
                catch (InvalidOperationException)
                {
                    // The process exited between discovery and inspection.
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    // A process outside the current user can simply be ignored.
                }
                finally
                {
                    process.Dispose();
                }
            }
        }

        private static void RemoveShortcuts()
        {
            DeleteKnownFile(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                ProductName + ".lnk"));
            string startMenuDirectory = GetStartMenuDirectory();
            DeleteKnownFile(Path.Combine(startMenuDirectory, ProductName + ".lnk"));
            DeleteKnownFile(Path.Combine(
                startMenuDirectory,
                "卸载" + ProductName + ".lnk"));
            TryDeleteEmptyDirectory(startMenuDirectory);
        }

        private static void RemoveUninstallRegistration()
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(UninstallRegistryPath, false);
            }
            catch (ArgumentException)
            {
                // The entry was already removed.
            }
        }

        private static string GetStartMenuDirectory()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                ProductName);
        }

        private static void DeleteKnownFile(string path)
        {
            if (!File.Exists(path))
            {
                return;
            }

            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }

        private static void TryDeleteEmptyDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path) &&
                    Directory.GetFileSystemEntries(path).Length == 0)
                {
                    Directory.Delete(path, false);
                }
            }
            catch (IOException)
            {
                // Unknown files are intentionally preserved.
            }
            catch (UnauthorizedAccessException)
            {
                // Unknown/protected files are intentionally preserved.
            }
        }

        private static void WaitForParent(int processId)
        {
            if (processId <= 0)
            {
                return;
            }

            try
            {
                using (Process parent = Process.GetProcessById(processId))
                {
                    parent.WaitForExit(10000);
                }
            }
            catch (ArgumentException)
            {
                // Parent already exited.
            }
        }

        private static void ScheduleTemporarySelfDelete(string executablePath)
        {
            if (IsInsideDirectory(executablePath, InstallDirectory))
            {
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
                    Arguments = "/d /c ping 127.0.0.1 -n 2 >nul & del /f /q " +
                        Quote(executablePath),
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
            }
            catch
            {
                // A harmless temporary uninstaller may remain in %TEMP%.
            }
        }

        private static bool HasArgument(string[] args, params string[] candidates)
        {
            for (int argIndex = 0; argIndex < args.Length; argIndex++)
            {
                for (int candidateIndex = 0;
                    candidateIndex < candidates.Length;
                    candidateIndex++)
                {
                    if (String.Equals(
                        args[argIndex],
                        candidates[candidateIndex],
                        StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static int ReadIntegerArgument(string[] args, string prefix)
        {
            for (int index = 0; index < args.Length; index++)
            {
                if (!args[index].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                int value;
                if (Int32.TryParse(
                    args[index].Substring(prefix.Length),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out value))
                {
                    return value;
                }
            }
            return 0;
        }

        private static bool IsInsideDirectory(string filePath, string directoryPath)
        {
            string directory = Path.GetFullPath(directoryPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                Path.DirectorySeparatorChar;
            string file = Path.GetFullPath(filePath);
            return file.StartsWith(directory, StringComparison.OrdinalIgnoreCase);
        }

        private static bool PathsEqual(string left, string right)
        {
            if (String.IsNullOrEmpty(left) || String.IsNullOrEmpty(right))
            {
                return false;
            }
            return String.Equals(
                Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }
    }
}
