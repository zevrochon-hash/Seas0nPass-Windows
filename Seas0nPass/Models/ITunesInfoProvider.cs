////
//
//  Seas0nPass
//
//  Copyright 2011 FireCore, LLC. All rights reserved.
//  http://firecore.com
//
////
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Seas0nPass.Interfaces;
using System.IO;
using Microsoft.Win32;
using System.Diagnostics;
using Seas0nPass.Utils;

namespace Seas0nPass.Models
{
    public class ITunesInfoProvider : IITunesInfoProvider
    {
        // Minimum compatible version - modern iTunes 12.x+ should work
        private static readonly Version compatibleITunesVersion = new Version("10.5");
        
        // Microsoft Store iTunes package family name
        private const string MicrosoftStoreITunesPackageFamily = "AppleInc.iTunes_nzyj5cx40ttqa";

        public ITunesInfo CheckITunesVersion()
        {
            string iTunesPath = GetITunesExePath();
            if (string.IsNullOrEmpty(iTunesPath))
            {
                return new ITunesInfo()
                {
                    RequiredVersion = compatibleITunesVersion.ToString(),
                    InstalledVersion = "",
                    IsCompatible = false,
                };
            }

            var fileVersionInfo = FileVersionInfo.GetVersionInfo(iTunesPath);
            var iTunesVersion = Version.Parse(fileVersionInfo.FileVersion);
            var iTunesInfo = new ITunesInfo()
            {
                IsCompatible = iTunesVersion >= compatibleITunesVersion,
                InstalledVersion = iTunesVersion.ToString(),
                RequiredVersion = compatibleITunesVersion.ToString()
            };
            
            LogUtil.LogEvent($"iTunes version check: Installed={iTunesVersion}, Required={compatibleITunesVersion}, Compatible={iTunesInfo.IsCompatible}");
            return iTunesInfo;
        }

        private readonly string _installer11RegistryPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        private readonly string _installer20RegistryPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData";
        private readonly string _localSystemUser = "S-1-5-18";
        private readonly string _products = "Products";
        private readonly string _registryPathSeparator = @"\";
        private readonly string _installProperties = "InstallProperties";
        private readonly string _displayName = "DisplayName";
        private readonly string _installLocation = "InstallLocation";

        public string GetITunesExePath()
        {
            LogUtil.LogEvent("Started iTunes exe search");
            
            // Strategy 1: Check common installation paths (desktop iTunes)
            var commonPaths = new[]
            {
                @"C:\Program Files\iTunes\iTunes.exe",
                @"C:\Program Files (x86)\iTunes\iTunes.exe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "iTunes", "iTunes.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "iTunes", "iTunes.exe")
            };

            foreach (var path in commonPaths)
            {
                if (File.Exists(path))
                {
                    LogUtil.LogEvent($"Found iTunes at common path: {path}");
                    return path;
                }
            }

            // Strategy 2: Check registry (Installer 1.1)
            RegistryView registryView = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default;
            LogUtil.LogEvent($"Using registry view {registryView}");
            var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, registryView);
            LogUtil.LogEvent($"Opened {baseKey} registry key");

            RegistryKey key11 = baseKey.OpenSubKey(_installer11RegistryPath);
            LogUtil.LogEvent($"Opened {key11} registry key");
            if (key11 != null)
            {
                string[] subKeyNames = key11.GetSubKeyNames();
                LogUtil.LogEvent($"Found {subKeyNames.Length} subKeyNames");
                foreach (string subKey in subKeyNames)
                {
                    RegistryKey installProperties = key11.OpenSubKey(subKey);
                    string iTunesExePath = GetITunesExePathInternal(installProperties);
                    if (!string.IsNullOrWhiteSpace(iTunesExePath))
                        return iTunesExePath;
                }
            }

            LogUtil.LogEvent($"iTunes was not found in {key11} registry key");

            // Strategy 3: Check registry (Installer 2.0)
            RegistryKey key20 = baseKey.OpenSubKey(
                            _installer20RegistryPath + _registryPathSeparator +
                            _localSystemUser + _registryPathSeparator +
                            _products
                        );
            LogUtil.LogEvent($"Opened {key20} registry key");
            if (key20 != null)
            {
                string[] subKeyNames = key20.GetSubKeyNames();
                LogUtil.LogEvent($"Found {subKeyNames.Length} subKeyNames");
                foreach (string subKey in subKeyNames)
                {
                    RegistryKey installProperties = key20.OpenSubKey(subKey + _registryPathSeparator + _installProperties);
                    string iTunesExePath = GetITunesExePathInternal(installProperties);
                    if (!string.IsNullOrWhiteSpace(iTunesExePath))
                        return iTunesExePath;
                }
            }

            LogUtil.LogEvent($"iTunes was not found in {key20} registry key");

            // Strategy 4: Check Microsoft Store iTunes (AppX)
            string storePath = GetMicrosoftStoreITunesPath();
            if (!string.IsNullOrEmpty(storePath))
            {
                LogUtil.LogEvent($"Found Microsoft Store iTunes at: {storePath}");
                return storePath;
            }

            // Strategy 5: Search in user's AppData (Microsoft Store apps)
            string appDataPath = GetAppDataITunesPath();
            if (!string.IsNullOrEmpty(appDataPath))
            {
                LogUtil.LogEvent($"Found iTunes in AppData at: {appDataPath}");
                return appDataPath;
            }

            LogUtil.LogEvent("iTunes not found in any known location");
            return "";
        }

        private string GetITunesExePathInternal(RegistryKey installProperties)
        {
            if (installProperties == null)
                return null;

            string name = (string)installProperties.GetValue(_displayName);
            if (name != "iTunes")
                return null;

            LogUtil.LogEvent($"Found iTunes in {installProperties}");
            string installPath = (string)installProperties.GetValue(_installLocation);
            if (string.IsNullOrWhiteSpace(installPath)) // skip corrupted registry entries with empty installPath
            {
                LogUtil.LogEvent($"iTunes registry entry in {installProperties} is corrupted - InstallPath is empty");
                return null;
            }

            string itunesExePath = Path.Combine(installPath, "iTunes.exe");
            LogUtil.LogEvent($"Path to iTunes is {itunesExePath}");
            return itunesExePath;
        }

        private string GetMicrosoftStoreITunesPath()
        {
            try
            {
                // Check for Microsoft Store iTunes via registry
                string registryPath = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\iTunes.exe";
                using (var key = Registry.CurrentUser.OpenSubKey(registryPath) ?? Registry.LocalMachine.OpenSubKey(registryPath))
                {
                    if (key != null)
                    {
                        string path = (string)key.GetValue("");
                        if (!string.IsNullOrEmpty(path) && File.Exists(path))
                        {
                            return path;
                        }
                    }
                }

                // Check WindowsApps folder (requires special permissions, but worth trying)
                string windowsAppsPath = @"C:\Program Files\WindowsApps";
                if (Directory.Exists(windowsAppsPath))
                {
                    try
                    {
                        var dirs = Directory.GetDirectories(windowsAppsPath, "AppleInc.iTunes_*");
                        foreach (var dir in dirs)
                        {
                            string exePath = Path.Combine(dir, "iTunes.exe");
                            if (File.Exists(exePath))
                            {
                                return exePath;
                            }
                        }
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // Expected - WindowsApps is protected
                    }
                }
            }
            catch (Exception ex)
            {
                LogUtil.LogEvent($"Error checking Microsoft Store iTunes: {ex.Message}");
            }
            return null;
        }

        private string GetAppDataITunesPath()
        {
            try
            {
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string packagesPath = Path.Combine(localAppData, "Packages");
                
                if (Directory.Exists(packagesPath))
                {
                    var dirs = Directory.GetDirectories(packagesPath, "AppleInc.iTunes_*");
                    foreach (var dir in dirs)
                    {
                        // Microsoft Store apps have the exe in a subfolder
                        var exeFiles = Directory.GetFiles(dir, "iTunes.exe", SearchOption.AllDirectories);
                        foreach (var exe in exeFiles)
                        {
                            if (File.Exists(exe))
                            {
                                return exe;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogUtil.LogEvent($"Error checking AppData iTunes: {ex.Message}");
            }
            return null;
        }
    }
}