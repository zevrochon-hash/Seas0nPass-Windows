using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Seas0nPass.Interfaces;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using Seas0nPass.Utils;

namespace Seas0nPass.Models
{
    /// <summary>
    /// Attempts to use iTunes COM interface (iTunesLib) for device restore.
    /// Uses late binding (reflection) so it doesn't require a compile-time reference.
    /// </summary>
    public class ITunesComAutomationModel : IITunesAutomationModel
    {
        public SynchronizationContext SyncContext { get; set; }
        public IFirmwareVersionModel FirmwareVersionModel { get; set; }
        public IITunesInfoProvider ITunesInfoProvider { get; set; }

        private object _iTunesApp = null;
        private Type _iTunesAppType = null;

        // Helper for case-insensitive contains (compatible with .NET Framework 4.8)
        private static bool ContainsIgnoreCase(string source, string value)
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(value))
                return false;
            return source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public void Run()
        {
            LogUtil.LogEvent("Attempting iTunes COM automation...");

            if (!InitializeComInterface())
            {
                LogUtil.LogEvent("Failed to initialize iTunes COM interface");
                return;
            }

            try
            {
                // Get the list of sources (devices)
                var sources = GetSources();
                if (sources == null)
                {
                    LogUtil.LogEvent("No sources found");
                    return;
                }

                // Find Apple TV source
                var appleTVSource = FindAppleTVSource(sources);
                if (appleTVSource == null)
                {
                    LogUtil.LogEvent("Apple TV source not found");
                    return;
                }

                LogUtil.LogEvent("Apple TV source found, attempting restore...");

                // Try to restore with custom IPSW
                // Note: The COM interface may not support custom IPSW restore directly
                // This is a best-effort attempt
                bool success = AttemptRestore(appleTVSource);
                
                if (success)
                {
                    LogUtil.LogEvent("COM-based restore initiated successfully");
                }
                else
                {
                    LogUtil.LogEvent("COM-based restore failed or not supported");
                }
            }
            catch (Exception ex)
            {
                LogUtil.LogEvent($"COM automation error: {ex.Message}");
                LogUtil.LogException(ex);
            }
        }

        private bool InitializeComInterface()
        {
            try
            {
                // Try to get the iTunes COM type from the registered COM object
                Type comType = Type.GetTypeFromProgID("iTunes.Application");
                if (comType == null)
                {
                    LogUtil.LogEvent("iTunes.Application ProgID not found");
                    return false;
                }

                _iTunesApp = Activator.CreateInstance(comType);
                _iTunesAppType = _iTunesApp.GetType();
                
                LogUtil.LogEvent("iTunes COM interface initialized successfully");
                return true;
            }
            catch (Exception ex)
            {
                LogUtil.LogEvent($"Failed to create iTunes COM instance: {ex.Message}");
                return false;
            }
        }

        private object GetSources()
        {
            try
            {
                // Get the Sources property
                PropertyInfo sourcesProperty = _iTunesAppType.GetProperty("Sources");
                if (sourcesProperty == null)
                {
                    LogUtil.LogEvent("Sources property not found on iTunes app");
                    return null;
                }

                return sourcesProperty.GetValue(_iTunesApp, null);
            }
            catch (Exception ex)
            {
                LogUtil.LogEvent($"Error getting Sources: {ex.Message}");
                return null;
            }
        }

        private object FindAppleTVSource(object sources)
        {
            try
            {
                // Sources is a collection - try to enumerate it
                var sourcesType = sources.GetType();
                
                // Try to get Count property
                PropertyInfo countProperty = sourcesType.GetProperty("Count");
                if (countProperty == null) return null;

                int count = (int)countProperty.GetValue(sources, null);
                LogUtil.LogEvent($"Found {count} sources");

                // Try to get Item method/indexer
                MethodInfo itemMethod = sourcesType.GetMethod("Item");
                if (itemMethod == null)
                {
                    // Try default indexer
                    itemMethod = sourcesType.GetMethod("get_Item");
                }

                if (itemMethod == null) return null;

                for (int i = 1; i <= count; i++) // COM collections are typically 1-based
                {
                    try
                    {
                        object source = itemMethod.Invoke(sources, new object[] { i });
                        if (source != null && IsAppleTVSource(source))
                        {
                            LogUtil.LogEvent($"Found Apple TV source at index {i}");
                            return source;
                        }
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                LogUtil.LogEvent($"Error enumerating sources: {ex.Message}");
            }
            return null;
        }

        private bool IsAppleTVSource(object source)
        {
            try
            {
                var sourceType = source.GetType();
                
                // Check Kind property (should be iTunesSourceKind.iTunesSourceKindDevice for devices)
                PropertyInfo kindProperty = sourceType.GetProperty("Kind");
                if (kindProperty != null)
                {
                    object kind = kindProperty.GetValue(source, null);
                    LogUtil.LogEvent($"Source kind: {kind}");
                }

                // Check Name property
                PropertyInfo nameProperty = sourceType.GetProperty("Name");
                if (nameProperty != null)
                {
                    string name = (string)nameProperty.GetValue(source, null);
                    LogUtil.LogEvent($"Source name: {name}");
                    if (name != null && (ContainsIgnoreCase(name, "Apple TV") ||
                                        ContainsIgnoreCase(name, "AppleTV")))
                    {
                        return true;
                    }
                }

                // Check Class property (some versions use this)
                PropertyInfo classProperty = sourceType.GetProperty("Class");
                if (classProperty != null)
                {
                    string className = (string)classProperty.GetValue(source, null);
                    if (className != null && ContainsIgnoreCase(className, "AppleTV"))
                    {
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private bool AttemptRestore(object appleTVSource)
        {
            try
            {
                var sourceType = appleTVSource.GetType();
                
                // Try to find a Restore method
                // The COM interface might have Restore, Update, or similar methods
                MethodInfo restoreMethod = sourceType.GetMethod("Restore");
                if (restoreMethod == null)
                {
                    // Try with parameters (some versions might accept IPSW path)
                    var methods = sourceType.GetMethods();
                    foreach (var m in methods)
                    {
                        if (ContainsIgnoreCase(m.Name, "Restore") ||
                            ContainsIgnoreCase(m.Name, "Update"))
                        {
                            LogUtil.LogEvent($"Found potential restore method: {m.Name}");
                            restoreMethod = m;
                            break;
                        }
                    }
                }

                if (restoreMethod == null)
                {
                    LogUtil.LogEvent("No Restore method found on Apple TV source");
                    return false;
                }

                // Check parameters
                var parameters = restoreMethod.GetParameters();
                LogUtil.LogEvent($"Restore method parameters: {parameters.Length}");

                if (parameters.Length == 0)
                {
                    // Simple restore - this will likely do a standard update, not custom IPSW
                    LogUtil.LogEvent("Calling parameterless Restore...");
                    restoreMethod.Invoke(appleTVSource, null);
                    return true;
                }
                else if (parameters.Length == 1 && parameters[0].ParameterType == typeof(string))
                {
                    // Might accept IPSW path
                    LogUtil.LogEvent($"Calling Restore with IPSW path: {FirmwareVersionModel.PatchedFirmwarePath}");
                    restoreMethod.Invoke(appleTVSource, new object[] { FirmwareVersionModel.PatchedFirmwarePath });
                    return true;
                }
                else
                {
                    LogUtil.LogEvent("Restore method has unexpected parameters");
                    foreach (var p in parameters)
                    {
                        LogUtil.LogEvent($"  Param: {p.Name} ({p.ParameterType})");
                    }
                }
            }
            catch (TargetInvocationException ex)
            {
                LogUtil.LogEvent($"Restore invocation failed: {ex.InnerException?.Message}");
            }
            catch (Exception ex)
            {
                LogUtil.LogEvent($"Restore error: {ex.Message}");
            }
            return false;
        }
    }
}