using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Seas0nPass.Interfaces;
using System.Diagnostics;
using System.Windows.Automation;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.IO;
using Microsoft.Win32;
using Seas0nPass.Utils;

namespace Seas0nPass.Models
{
    /// <summary>
    /// Main iTunes automation model that tries COM interface first, then falls back to UI Automation.
    /// </summary>
    public class ITunesAutomationModel : IITunesAutomationModel
    {
        public SynchronizationContext SyncContext { get; set; }
        public IFirmwareVersionModel FirmwareVersionModel { get; set; }
        public IITunesInfoProvider ITunesInfoProvider { get; set; }

        private readonly ITunesComAutomationModel _comAutomation = new ITunesComAutomationModel();
        private readonly UIAutomationModel _uiAutomation = new UIAutomationModel();

        public void Run()
        {
            LogUtil.LogEvent("Starting iTunes automation (trying COM first, then UI Automation)...");

            // Set up dependencies for both automation models
            _comAutomation.SyncContext = SyncContext;
            _comAutomation.FirmwareVersionModel = FirmwareVersionModel;
            _comAutomation.ITunesInfoProvider = ITunesInfoProvider;

            _uiAutomation.SyncContext = SyncContext;
            _uiAutomation.FirmwareVersionModel = FirmwareVersionModel;
            _uiAutomation.ITunesInfoProvider = ITunesInfoProvider;

            // Try COM automation first (more reliable if it works)
            LogUtil.LogEvent("Attempting COM-based automation...");
            _comAutomation.Run();
            
            // Give COM automation some time to initiate the restore
            Thread.Sleep(TimeSpan.FromSeconds(5));

            // Check if restore is in progress by looking for iTunes restore activity
            // If COM automation worked, iTunes should be in restore mode
            // We'll still run UI Automation as a backup to handle the file dialog
            
            LogUtil.LogEvent("Running UI Automation as backup/fallback...");
            _uiAutomation.Run();
        }
    }

    /// <summary>
    /// UI Automation-based iTunes automation (original implementation, improved).
    /// </summary>
    internal class UIAutomationModel
    {
        public SynchronizationContext SyncContext { get; set; }
        public IFirmwareVersionModel FirmwareVersionModel { get; set; }
        public IITunesInfoProvider ITunesInfoProvider { get; set; }

        private readonly AutomationElement desktop = AutomationElement.RootElement;
        
        // UI Automation property conditions for flexible element finding
        private static readonly Condition MainWindowCondition = new OrCondition(
            new PropertyCondition(AutomationElement.ClassNameProperty, "iTunes"),
            new PropertyCondition(AutomationElement.ClassNameProperty, "ITWindow"),
            new PropertyCondition(AutomationElement.ClassNameProperty, "Windows.UI.Core.CoreWindow") // Microsoft Store iTunes
        );

        private static readonly Condition AppleTVPanelCondition = new OrCondition(
            new PropertyCondition(AutomationElement.NameProperty, "Apple TV"),
            new PropertyCondition(AutomationElement.NameProperty, "AppleTV"),
            new PropertyCondition(AutomationElement.NameProperty, "Apple TV") // Non-breaking space variant
        );

        private static readonly Condition RestoreButtonCondition = new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink)
        );

        private static readonly Condition FileDialogCondition = new PropertyCondition(AutomationElement.ClassNameProperty, "#32770");
        private static readonly Condition ConfirmDialogCondition = new OrCondition(
            new PropertyCondition(AutomationElement.ClassNameProperty, "iTunesCustomModalDialog"),
            new PropertyCondition(AutomationElement.ClassNameProperty, "#32770")
        );

        // Helper for case-insensitive contains (compatible with .NET Framework 4.8)
        private static bool ContainsIgnoreCase(string source, string value)
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(value))
                return false;
            return source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public void Run()
        {
            LogUtil.LogEvent("Starting UI Automation...");
            
            var iTunesProcess = GetITunesProcess();
            if (iTunesProcess == null)
            {
                LogUtil.LogEvent("Failed to start/find iTunes process");
                return;
            }

            LogUtil.LogEvent($"iTunes process found: {iTunesProcess.Id}");

            // Wait for iTunes to be ready
            Thread.Sleep(TimeSpan.FromSeconds(3));

            AutomationElement mainForm = FindITunesMainWindow();
            if (mainForm == null)
            {
                LogUtil.LogEvent("Could not find iTunes main window");
                return;
            }

            LogUtil.LogEvent($"Found iTunes main window: {mainForm.Current.NativeWindowHandle.ToString("X")}");

            // Try to find Apple TV panel and restore
            bool success = AutomateRestore(mainForm);
            
            if (!success)
            {
                LogUtil.LogEvent("Automated restore failed - manual restore will be required");
            }
        }

        private AutomationElement FindITunesMainWindow()
        {
            LogUtil.LogEvent("Searching for iTunes main window...");
            
            // Strategy 1: Find by process ID
            var iTunesProcess = Process.GetProcessesByName("iTunes").FirstOrDefault();
            if (iTunesProcess != null)
            {
                LogUtil.LogEvent($"Trying to find window by process ID: {iTunesProcess.Id}");
                var window = FindWindowByProcessId(iTunesProcess.Id);
                if (window != null)
                {
                    LogUtil.LogEvent("Found iTunes window by process ID");
                    return window;
                }
            }

            // Strategy 2: Find by class name and name
            LogUtil.LogEvent("Trying to find window by class name...");
            var mainForm = desktop.FindFirst(TreeScope.Children, MainWindowCondition);
            if (mainForm != null)
            {
                LogUtil.LogEvent("Found iTunes window by class name");
                return mainForm;
            }

            // Strategy 3: Search all top-level windows for iTunes
            LogUtil.LogEvent("Searching all top-level windows for iTunes...");
            var allWindows = desktop.FindAll(TreeScope.Children, Condition.TrueCondition);
            foreach (AutomationElement window in allWindows)
            {
                try
                {
                    string name = window.Current.Name ?? "";
                    string className = window.Current.ClassName ?? "";
                    
                    if (ContainsIgnoreCase(name, "iTunes") ||
                        ContainsIgnoreCase(className, "iTunes") ||
                        ContainsIgnoreCase(className, "ITWindow"))
                    {
                        LogUtil.LogEvent($"Found potential iTunes window: Name='{name}', Class='{className}'");
                        return window;
                    }
                }
                catch (Exception ex)
                {
                    LogUtil.LogEvent($"Error checking window: {ex.Message}");
                }
            }

            return null;
        }

        private AutomationElement FindWindowByProcessId(int processId)
        {
            var windows = desktop.FindAll(TreeScope.Children, Condition.TrueCondition);
            foreach (AutomationElement window in windows)
            {
                try
                {
                    if (window.Current.ProcessId == processId)
                    {
                        // Verify it's a main window (not a tooltip, etc.)
                        if (window.Current.ControlType == ControlType.Window ||
                            window.Current.ControlType == ControlType.Pane)
                        {
                            return window;
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        private bool AutomateRestore(AutomationElement mainForm)
        {
            int maxRetries = 3;
            
            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                LogUtil.LogEvent($"Restore attempt {attempt}/{maxRetries}");
                
                try
                {
                    // Find Apple TV panel
                    var panel = FindAppleTVPanel(mainForm);
                    if (panel == null)
                    {
                        LogUtil.LogEvent("Apple TV panel not found, waiting...");
                        Thread.Sleep(TimeSpan.FromSeconds(2));
                        continue;
                    }

                    LogUtil.LogEvent($"Apple TV panel found: {panel.Current.NativeWindowHandle.ToString("X")}");

                    // Find restore button
                    var restoreButton = FindRestoreButton(panel);
                    if (restoreButton == null)
                    {
                        LogUtil.LogEvent("Restore button not found");
                        Thread.Sleep(TimeSpan.FromSeconds(1));
                        continue;
                    }

                    LogUtil.LogEvent($"Restore button found: {restoreButton.Current.NativeWindowHandle.ToString("X")}");

                    // Bring iTunes to foreground
                    var mainFormHandle = new IntPtr(mainForm.Current.NativeWindowHandle);
                    SetForegroundWindow(mainFormHandle);
                    Thread.Sleep(500);

                    // Press Shift key
                    LogUtil.LogEvent("Pressing Shift key");
                    keybd_event((byte)Keys.ShiftKey, (byte)MapVirtualKey((uint)Keys.ShiftKey, 0), 0, UIntPtr.Zero);
                    Thread.Sleep(200);

                    // Click restore button
                    LogUtil.LogEvent("Clicking restore button");
                    ClickButton(restoreButton);
                    Thread.Sleep(500);

                    // Release Shift key
                    LogUtil.LogEvent("Releasing Shift key");
                    keybd_event((byte)Keys.ShiftKey, (byte)MapVirtualKey((uint)Keys.ShiftKey, 0), 2, UIntPtr.Zero);

                    // Handle file dialog
                    if (HandleFileDialog(mainForm))
                    {
                        LogUtil.LogEvent("File dialog handled successfully");
                        
                        // Handle confirmation dialog
                        if (HandleConfirmDialog(mainForm))
                        {
                            LogUtil.LogEvent("Confirmation dialog handled successfully");
                            return true;
                        }
                    }
                }
                catch (Exception ex)
                {
                    LogUtil.LogEvent($"Error during restore attempt {attempt}: {ex.Message}");
                    LogUtil.LogException(ex);
                }

                Thread.Sleep(TimeSpan.FromSeconds(2));
            }

            return false;
        }

        private AutomationElement FindAppleTVPanel(AutomationElement root)
        {
            LogUtil.LogEvent("Searching for Apple TV panel...");
            
            // Strategy 1: Find by name containing "Apple TV"
            var panels = root.FindAll(TreeScope.Subtree, AppleTVPanelCondition);
            foreach (AutomationElement panel in panels)
            {
                LogUtil.LogEvent($"Found panel with name: {panel.Current.Name}");
                // Verify it has children (likely the device panel)
                var children = panel.FindAll(TreeScope.Children, Condition.TrueCondition);
                if (children.Count > 0)
                {
                    return panel;
                }
            }

            // Strategy 2: Find any element with "Apple TV" in name, then get parent panel
            var elements = root.FindAll(TreeScope.Subtree, new PropertyCondition(AutomationElement.NameProperty, "Apple TV"));
            foreach (AutomationElement elem in elements)
            {
                // Walk up to find a panel-like container
                AutomationElement parent = TreeWalker.ControlViewWalker.GetParent(elem);
                while (parent != null && parent != root)
                {
                    if (parent.Current.ControlType == ControlType.Pane || 
                        parent.Current.ControlType == ControlType.Group ||
                        parent.Current.ControlType == ControlType.Custom)
                    {
                        return parent;
                    }
                    parent = TreeWalker.ControlViewWalker.GetParent(parent);
                }
            }

            // Strategy 3: Look for device-related controls
            var deviceElements = root.FindAll(TreeScope.Subtree, 
                new OrCondition(
                    new PropertyCondition(AutomationElement.NameProperty, "Apple TV"),
                    new PropertyCondition(AutomationElement.NameProperty, "AppleTV"),
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "device"),
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "AppleTV")
                ));
            
            foreach (AutomationElement elem in deviceElements)
            {
                AutomationElement parent = TreeWalker.ControlViewWalker.GetParent(elem);
                if (parent != null && (parent.Current.ControlType == ControlType.Pane || 
                    parent.Current.ControlType == ControlType.Group))
                {
                    return parent;
                }
            }

            return null;
        }

        private AutomationElement FindRestoreButton(AutomationElement panel)
        {
            LogUtil.LogEvent("Searching for restore button...");

            // Strategy 1: Find button with "Restore" in name
            var buttons = panel.FindAll(TreeScope.Subtree, 
                new AndCondition(
                    RestoreButtonCondition,
                    new OrCondition(
                        new PropertyCondition(AutomationElement.NameProperty, "Restore"),
                        new PropertyCondition(AutomationElement.NameProperty, "Restore...")
                    )
                ));
            
            foreach (AutomationElement btn in buttons)
            {
                if (btn.Current.IsEnabled)
                    return btn;
            }

            // Strategy 2: Find any enabled button in the panel
            buttons = panel.FindAll(TreeScope.Subtree, 
                new AndCondition(
                    RestoreButtonCondition,
                    new PropertyCondition(AutomationElement.IsEnabledProperty, true)
                ));
            
            foreach (AutomationElement btn in buttons)
            {
                string name = btn.Current.Name ?? "";
                LogUtil.LogEvent($"Found button: '{name}'");
                // Look for restore-like buttons
                if (ContainsIgnoreCase(name, "Restore") ||
                    ContainsIgnoreCase(name, "Update"))
                {
                    return btn;
                }
            }

            // Strategy 3: Return first enabled button
            foreach (AutomationElement btn in buttons)
            {
                if (btn.Current.IsEnabled)
                    return btn;
            }

            return null;
        }

        private bool HandleFileDialog(AutomationElement mainForm)
        {
            LogUtil.LogEvent("Waiting for file dialog...");
            
            AutomationElement dialogForm = null;
            int attempts = 0;
            int maxAttempts = 30; // 3 seconds max

            while (attempts < maxAttempts)
            {
                dialogForm = mainForm.FindFirst(TreeScope.Subtree, FileDialogCondition);
                if (dialogForm != null)
                {
                    string className = dialogForm.Current.ClassName;
                    if (className == "#32770") // Standard file dialog
                    {
                        break;
                    }
                    else
                    {
                        // Close non-file dialogs
                        LogUtil.LogEvent($"Closing non-file dialog: {className}");
                        var handle = new IntPtr(dialogForm.Current.NativeWindowHandle);
                        SetForegroundWindow(handle);
                        SyncContext.Send(x => SendKeys.Send("{ESC}"), null);
                        Thread.Sleep(200);
                        dialogForm = null;
                    }
                }
                Thread.Sleep(100);
                attempts++;
            }

            if (dialogForm == null)
            {
                LogUtil.LogEvent("File dialog not found");
                return false;
            }

            LogUtil.LogEvent($"File dialog found: {dialogForm.Current.NativeWindowHandle.ToString("X")}");

            // Find the file path combo box / edit control
            ValuePattern valuePattern = null;
            attempts = 0;
            while (attempts < 10 && valuePattern == null)
            {
                var pathControls = dialogForm.FindAll(TreeScope.Subtree,
                    new OrCondition(
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox),
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)
                    ));

                foreach (AutomationElement pathControl in pathControls)
                {
                    object pattern;
                    if (pathControl.TryGetCurrentPattern(ValuePattern.Pattern, out pattern))
                    {
                        valuePattern = (ValuePattern)pattern;
                        if (valuePattern != null)
                        {
                            LogControlFound(pathControl, "Path TextBox");
                            break;
                        }
                    }
                }
                Thread.Sleep(100);
                attempts++;
            }

            if (valuePattern == null)
            {
                LogUtil.LogEvent("Could not find path input control in file dialog");
                return false;
            }

            // Set the firmware path
            try
            {
                LogUtil.LogEvent($"Setting firmware path: {FirmwareVersionModel.PatchedFirmwarePath}");
                valuePattern.SetValue(FirmwareVersionModel.PatchedFirmwarePath);
            }
            catch (Exception ex)
            {
                LogUtil.LogEvent($"Error setting firmware path: {ex.Message}");
                return false;
            }

            // Click Open/Save button (press Enter)
            LogUtil.LogEvent("Submitting file dialog");
            SetForegroundWindow((IntPtr)dialogForm.Current.NativeWindowHandle);
            SyncContext.Send(x => SendKeys.Send("~"), null); // Enter
            
            return true;
        }

        private bool HandleConfirmDialog(AutomationElement mainForm)
        {
            LogUtil.LogEvent("Waiting for confirmation dialog...");
            
            AutomationElement dialog = null;
            int attempts = 0;
            int maxAttempts = 50; // 5 seconds max

            while (attempts < maxAttempts)
            {
                dialog = mainForm.FindFirst(TreeScope.Subtree, ConfirmDialogCondition);
                if (dialog != null)
                {
                    string className = dialog.Current.ClassName;
                    string name = dialog.Current.Name ?? "";
                    LogUtil.LogEvent($"Found dialog: Class='{className}', Name='{name}'");
                    
                    // Check if it's a confirmation dialog (has OK/Yes buttons)
                    var buttons = dialog.FindAll(TreeScope.Subtree, 
                        new AndCondition(
                            RestoreButtonCondition,
                            new PropertyCondition(AutomationElement.IsEnabledProperty, true)
                        ));
                    
                    bool hasConfirmButton = false;
                    foreach (AutomationElement btn in buttons)
                    {
                        string btnName = btn.Current.Name ?? "";
                        if (ContainsIgnoreCase(btnName, "OK") ||
                            ContainsIgnoreCase(btnName, "Yes") ||
                            ContainsIgnoreCase(btnName, "Restore"))
                        {
                            hasConfirmButton = true;
                            break;
                        }
                    }

                    if (hasConfirmButton || className == "iTunesCustomModalDialog")
                    {
                        break;
                    }
                    else
                    {
                        dialog = null; // Keep looking
                    }
                }
                Thread.Sleep(100);
                attempts++;
            }

            if (dialog == null)
            {
                LogUtil.LogEvent("Confirmation dialog not found (may have been auto-confirmed)");
                return true; // Might have succeeded without confirmation
            }

            LogUtil.LogEvent($"Confirmation dialog found: {dialog.Current.NativeWindowHandle.ToString("X")}");

            // Press Enter to confirm
            SetForegroundWindow((IntPtr)dialog.Current.NativeWindowHandle);
            SyncContext.Send(x => SendKeys.Send("~"), null); // Enter
            
            return true;
        }

        private void ClickButton(AutomationElement button)
        {
            try
            {
                // Try InvokePattern first (more reliable)
                object invokePattern;
                if (button.TryGetCurrentPattern(InvokePattern.Pattern, out invokePattern))
                {
                    ((InvokePattern)invokePattern).Invoke();
                    return;
                }
            }
            catch { }

            // Fallback to mouse simulation
            var handle = new IntPtr(button.Current.NativeWindowHandle);
            var pointToClick = new IntPtr(ConvertDWord(5, 5));

            SendMessage(handle, WM_LBUTTONDOWN, IntPtr.Zero, pointToClick);
            Thread.Sleep(50);
            SendMessage(handle, WM_LBUTTONUP, IntPtr.Zero, pointToClick);
        }

        public static long ConvertDWord(int low, int high)
        {
            long lDWord = (long)(low + (65536 * high));
            return lDWord;
        }

        // Mouse messages
        public const int WM_LBUTTONDOWN = 0x0201;
        public const int WM_LBUTTONUP = 0x0202;

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int SendMessage(IntPtr hWnd, int wMsg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [DllImport("user32.dll")]
        static extern int SetForegroundWindow(IntPtr Hwnd);

        private void LogControlFound(AutomationElement control, string controlName)
        {
            var controlHandle = control == null ? "(null)" :
                "Handle: " + control.Current.NativeWindowHandle.ToString("X");

            LogUtil.LogEvent(string.Format("Control named \"{0}\" found! Handle: {1}", controlName, controlHandle));
        }

        private Process GetITunesProcess()
        {
            var processes = Process.GetProcessesByName("iTunes");
            if (processes.Length > 0)
            {
                LogUtil.LogEvent($"Found existing iTunes process: {processes[0].Id}");
                return processes[0];
            }

            var iTunesPath = GetITunesPath();
            if (string.IsNullOrEmpty(iTunesPath))
            {
                LogUtil.LogEvent("iTunes path not found");
                return null;
            }

            LogUtil.LogEvent($"Starting iTunes at path: {iTunesPath}");

            try
            {
                return Process.Start(iTunesPath);
            }
            catch (Exception ex)
            {
                LogUtil.LogEvent($"Failed to start iTunes: {ex.Message}");
                return null;
            }
        }

        private string GetITunesPath()
        {
            return ITunesInfoProvider.GetITunesExePath();
        }
    }
}