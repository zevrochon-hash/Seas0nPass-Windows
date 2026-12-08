# Seas0nPass for Windows

Windows version of the jailbreak tool for Apple TV 2G (2nd generation).

## About

Seas0nPass is a tool that creates a custom jailbroken IPSW firmware for the Apple TV 2G. It supports iOS versions up to 6.2.1 (tethered) and 5.3 (untethered).

**Note:** This is a legacy tool. The Apple TV 2G is no longer supported by Apple, and this tool may not work with modern versions of iTunes (12.x+) without the modifications included in this fork.

## Supported Firmware Versions

- 4.2.1 (8C154) - Tethered
- 4.3 (8F191m, 8F202, 8F305, 8F455) - Tethered/Untethered
- 4.4 (9A334v) - Untethered
- 4.4.1 (9A335a) - Untethered
- 4.4.2 (9A336a) - Untethered
- 4.4.3 (9A405l) - Untethered
- 4.4.4 (9A406a) - Untethered (default)

## Requirements

- Windows 7 or later (x86 or x64)
- Microsoft .NET Framework 4.0 or later
- iTunes 10.5 or later this is the update in this fork. it should work with newer itunes.
- Apple TV 2G (model A1378)
- Micro USB cable
- Aluminum Apple TV remote (white plastic remote will NOT work)

## Changes in This Fork (vs. Original)

This fork includes several important fixes to make Seas0nPass work with modern iTunes (12.x+) and modern Windows:

### 1. HTTPS/TLS 1.2 Support
- All firmware download URLs updated from HTTP to HTTPS
- Added TLS 1.2 and 1.1 support for .NET 4.0
- Added `ServicePointManager.SecurityProtocol` configuration

### 2. Improved iTunes Detection
- Supports Microsoft Store version of iTunes
- Checks multiple installation locations (Program Files, AppData, WindowsApps)
- Falls back to registry-based detection for legacy installations

### 3. Dual-Mode iTunes Automation
- **COM Automation (Primary):** Attempts to use iTunes COM interface (iTunesLib) for device restore
- **UI Automation (Fallback):** Uses Windows UI Automation as a backup
- More robust element finding with multiple strategies
- Better handling of modern iTunes UI (class names, window types)

### 4. Enhanced UI Automation
- Multiple strategies for finding iTunes main window
- Flexible Apple TV panel detection (handles different naming conventions)
- Improved restore button detection
- Better file dialog and confirmation dialog handling
- Uses `InvokePattern` where available (more reliable than mouse simulation)

### 5. Better Error Handling and Logging
- More detailed logging throughout the automation process
- Graceful fallbacks when automation methods fail
- Improved error messages for troubleshooting

## Building from Source

### Prerequisites
- Visual Studio 2010 or later (Express edition works)
- .NET Framework 4.0 SDK

### Build Steps
1. Open `Seas0nPass.sln` in Visual Studio
2. Select "Release" configuration and "x86" platform
3. Build the solution (Build → Build Solution)
4. The executable will be in `Seas0nPass/bin/Release/`

## Usage

1. **Download/Build** Seas0nPass and extract to a folder
2. **Install iTunes** (latest version recommended)
3. **Run Seas0nPass.exe** as Administrator
4. **Select "Create IPSW"** - this will:
   - Download the selected firmware from Apple
   - Create a custom jailbroken IPSW
   - Save it to your Documents/Seas0nPass folder
5. **Put Apple TV in DFU Mode:**
   - Connect Apple TV to power
   - Connect micro USB cable to computer
   - Hold MENU + PLAY/PAUSE on aluminum remote for 7 seconds
   - Release when light flashes rapidly
6. **Restore:** Seas0nPass will attempt to automatically restore via iTunes
   - If automatic restore fails, use manual method:
     - Open iTunes, select Apple TV
     - Hold Shift and click Restore
     - Select the custom IPSW from Documents/Seas0nPass

## Troubleshooting

### "iTunes not found" or version error
- Ensure iTunes is installed (desktop or Microsoft Store version)
- Try reinstalling iTunes from apple.com/itunes

### Download fails
- Check internet connection and firewall
- The tool now uses HTTPS; ensure TLS 1.2 is enabled on Windows
- On Windows 7, you may need to install KB3140245 update

### Automation fails (iTunes doesn't restore automatically)
- This is common with modern iTunes versions
- Use the manual restore method (Shift+Click Restore in iTunes)
- Ensure no other Apple devices are connected

### "Not enough free space"
- Ensure at least 3.5GB free on system drive
- Clean temp files: `%TEMP%\Seas0nPass`

### Antivirus interference
- Temporarily disable antivirus during jailbreak
- Add Seas0nPass folder to exclusions

## Known Limitations

- **Apple TV 3G and later are NOT supported**
- **Windows only** (Mac version available at firecore/Seas0nPass)
- **Tethered boot required** for iOS 6.x (use "Boot Tethered" option)
- iTunes 12.x UI changes may break automation; manual restore is reliable

## Credits

Original Seas0nPass by FireCore, LLC
- Portions by Joshua Hill (p0sixninja)
- Portions by planetbeing
- Portions by iPhone Dev Team
- Portions by Chronic Dev Team

This fork maintained by [zevrochon-hash](https://github.com/zevrochon-hash)

## License

GNU General Public License v3.0 - see [LICENSE](https://www.gnu.org/licenses/gpl-3.0.html) or Credits.rtf

## Related Projects

- [Seas0nPass for Mac](https://github.com/firecore/Seas0nPass)
- [aTV Flash (black)](https://github.com/firecore/atvflash-black)
- [Saving Firmware Signatures](https://support.firecore.com/hc/en-us/articles/215090607-Saving-Firmware-Signatures)
