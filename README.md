# SafeDrive Cleaner v3.3.6 (Build 3.3.6)

**SafeDrive Cleaner** is a hybrid **Rust Native Core (`safedrive_core.dll`) + .NET 10 WPF & WinForms Tray** Windows 11 desktop utility, designed to safely analyze `C:\` disk usage with multi-core NTFS scanning (`jwalk`) and parallel SHA-256 hashing (`rayon` + `sha2`), surface developer/IDE/system bloat, clean temporary files with mandatory safety confirmation, manage installed apps and matched setup installers, and run with a low-RAM startup footprint.

---

## Key Features

### 1. Storage Overview
- Live `Local Disk (C:)` capacity, free space, used percentage progress bars, and session reclaimed total.
- Quick **Standard User / Administrator** status badge with a one-click **Run as Admin** elevation action.
- Interactive summary cards jumping straight to **Junk & Caches**, **Leftover App Data**, and **Large Files & Duplicates**.
- Folder breakdown table measuring `Downloads`, `Documents`, `Pictures`, `Videos`, `Music`, `AppData\Local`, `AppData\Roaming`, `Program Files`, `Program Files (x86)`, `ProgramData`, and virtual mounts (`CrossDevice`).

### 2. Deep C: Folder Tree Explorer
- Recursive `C:\` analyzer (`DriveTreeScannerService`) up to depth 5 calculating real disk sizes, percentage-of-parent share bars, file counts, and last-modified timestamps.
- Live **Drive Tree Analysis** breakdown strip (`Bloat`, `AI/SDK`, `OS`) plus category filter chips (`All Folders`, `Caches & Bloat`, `AI & SDKs`, `User Files`, `Heavy (>=1 GB)`) and instant folder/path search (`TreeSearchBox`).
- Junction & reparse-point safe (`FileSystemHelper.MeasurePath`) so virtual phone mounts or OS links never double-count space.
- Dynamic bloat detection (`node_modules`, `.venv`, `build`, `.dart_tool`, `scratch`, `ota-artifacts`, `Crashpad`, `SquirrelTemp`, `Cache`, `Code Cache`, `GPUCache`, `DawnGraphiteCache`, `Logs`).
- Color-coded `CategoryTag` classification pills (`Build Bloat`, `Safe Cache`, `AI / Models`, `IDE / SDK`, `Protected OS`, `Virtual / Link`, `Downloads`, `Media & Docs`, `Installed Apps`, `AppData`), animated 90° rotating expand chevrons, and **Expand Top** / **Expand Heavy (>=100 MB)** / **Collapse All** / **Clean Selected Folder...** actions.

### 3. Junk & Caches
- Zero-risk temp & crash dumps (`%TEMP%`, `C:\Windows\Temp`, `WinGet` temp, `Local\CrashDumps`, `WER`, `.gradle\.tmp`), browser HTTP/Code/GPU caches (Chrome, Edge, Brave, Firefox), GPU shader caches (`D3DSCache`, NVIDIA `DXCache`/`GLCache`, AMD `DxCache`), Windows Update/Delivery Optimization caches, and rebuildable IDE/dev caches (`.dartServer`, VS Code, Cursor, Antigravity, `.gradle\caches`, `uv`, `pip`, `npm`, `pnpm`).
- Filterable via chips (`All Caches`, `Zero-Risk & Temp`, `Browser & GPU`, `Dev & IDE Caches`, `Optional & System`) with live category breakdown totals.
- Version-aware IDE/SDK protection (`KeepNewestSdkVersions`): flags only older `AndroidStudio*` / Android `ndk\*` folders while keeping the latest version untouched.
- Every deletion opens `ConfirmationDialog` (no silent destructive deletion), with extra verification checkboxes required for sensitive items.

### 4. Apps, Leftovers & Setup EXEs (Split View)
- **Left Panel — Installed Apps**:
  - Aggregates desktop apps from Registry `Uninstall` keys (`HKLM` 64-bit, `HKLM\WOW6432Node`, `HKCU`), `Program Files`, `LocalAppData\Programs`, running processes, and Store (`Appx`) packages.
  - Displays each app's resolved icon (`AppIconConverter` from `DisplayIcon`, `InstallLocation`, `UninstallString`, or program directory `.exe`/`.ico`), searchable via a Windows 11 search box (`SearchTextBoxStyle`).
  - Actions: **Uninstall App...** (prompts before launching official uninstaller or opens Windows Apps & Features for Store apps) and **Open Folder**.
- **Right Panel — Cleanup Candidates**:
  - Filterable across **All Cleanup**, **Leftover Folders**, **Matched EXEs** (downloaded `.exe`/`.msi`/`.msix` setup files in `Downloads`, `Desktop`, `Documents` whose names match already-installed apps), and **Extra App Clean**.

### 5. Large Files & Duplicate Finder
- **Large Files Across C:**: Scans `Downloads`, `Documents`, `Desktop`, `Videos`, `Local\Temp`, `.ollama\models`, `Android\Sdk\system-images`, `ProgramData\NVIDIA*`, `ProgramData\Package Cache`, `Windows\Temp`, `Windows\Logs`, `Windows\Minidump`, `Windows\SoftwareDistribution\Download`, and non-OS root directories on `C:\`. Filterable by **All**, **Non-Personal / Bloat**, **Installers & ISOs**, and **Videos & Other**.
- **Duplicates & Overlaps**: Groups files >= configurable threshold (`5–100 MB`) by byte size first, confirms exact matches by **SHA-256**, and supports **Keep Newest** / **Keep Oldest** selection plus overlapping runtime/app folder checks.

### 6. System Tray & In-App Update Check
- Custom Windows 11 themed **Tray Flyout** (`TrayFlyoutWindow`) with free space chip, **Open SafeDrive Cleaner**, **Quick Clear Temp Files**, **Scan C: Drive**, **Check for Updates**, and **Exit**.
- Local installer update detector (`AppUpdateService`) scanning `Desktop`, `Desktop\Step-by-step installer`, `Downloads`, and project output folders for newer `SafeDriveCleanerSetup-*.exe` releases.

---

## Icon & Animation System

- **Vector Sidebar Icons (`GlyphToGeometryConverter`, `MainWindow.xaml`)**:
  - Sidebar navigation items use crisp, dual-layered WPF `<Path>` vector geometries (`IconFillLayer` + `IconStrokeLayer`) rather than thin font outlines.
  - Icons remain **unfilled outlines** when inactive, stay locked **strictly in position** (no vertical bounce or rotation), and morph smoothly from **unfilled → filled** with a subtle centered pulse when selected.
- **Professional Scan Indicator**:
  - **Scan C: Drive** keeps its magnifying-glass vector icon upright at all times with a gentle opacity pulse during active scans alongside the status progress bar.
- **Installed App Icons (`AppIconConverter`)**:
  - Resolves and extracts `24x24` frozen `BitmapSource` thumbnails lazily via an LRU cache capped at `160` entries (~350 KB max), immediately disposing native Win32 `Icon` handles.
- **Application & Installer Branding (`Assets/`)**:
  - Multi-resolution icon (`Assets/app.ico`, built from `Assets/app_icon.png`) and custom Inno Setup wizard graphics (`Assets/wizard_large.bmp` sidebar banner and `Assets/wizard_small.bmp` header emblem).

---

## Memory Management & Performance Design

1. **Cached Startup Scan Report (`ScanReportService`, `Models/ScanReport.cs`)**:
   - On first run (or whenever a deep scan or cleanup completes), SafeDrive Cleaner saves a compact JSON report to `%LocalAppData%\SafeDriveCleaner\scan_report.json`.
   - On subsequent launches (when **Use Cached Scan Report on Startup** is enabled in Settings), it loads the saved report in milliseconds, automatically prunes any files/folders that no longer exist on disk, resets checkboxes safely, and avoids re-crawling `C:\` at startup.
2. **Fast NTFS Scanning & UI Responsiveness**:
   - `FileSystemHelper.MeasurePath` uses single-pass zero-allocation `FileSystemEnumerable`, `DriveTreeScannerService` uses single-pass `EnumerateFileSystemInfos`, `Progress<string>` UI updates are throttled (~110 ms), and `BulkObservableCollection<T>` updates DataGrids in a single batch notification.
3. **Structured Activity History (`ViewLogs`)**:
   - `HistoryGrid` displays color-coded event badges (`Scan`, `Cleaned`, `Memory`, `Update`, `Error`), timestamps, session reclaimed totals, filter chips, instant search, and one-click **Copy Log**.
4. **Heap Compaction & Working Set Trimming (`Helpers/MemoryManager.cs`)**:
   - Runs `GC.Collect(..., blocking: true, compacting: true)` + LOH compaction (`GCLargeObjectHeapCompactionMode.CompactOnce`) + `SetProcessWorkingSetSizeEx` working-set trim automatically after heavy deep scans and when minimized to tray.
   - Live status bar indicator (`RAM: XX MB · Optimize`) lets users monitor and trim memory in one click.
5. **Collection, UI & Scanner Efficiency**:
   - **UI Virtualization**: `DataGrid` and `TreeView` enable row/column virtualization and container recycling (`VirtualizingPanel.IsVirtualizing="True"`, `VirtualizationMode="Recycling"`).
   - **Bounded Buffers**: `AppIconConverter` caps cached bitmaps (`160`), history events are capped (`300`), and `DriveTreeScannerService` caps deep subtree display nodes (`150` per folder beyond root depth).
   - **Size-First & Bucket-Clear Scanning**: `LargeFilesAndOverviewScanner` filters files below size thresholds *before* string allocation/hashing, and `DuplicateFinderService` clears unique-size buckets before computing SHA-256 hashes.

---

## Project Structure

```text
SafeDriveCleaner/
├── Assets/
│   ├── app.ico                     # Multi-size Windows 11 app & setup icon
│   ├── app_icon.png                # 512x512 rounded squircle source PNG
│   ├── wizard_large.bmp            # Inno Setup sidebar banner (328x628)
│   └── wizard_small.bmp            # Inno Setup header icon (110x116)
├── Converters/
│   ├── AppIconConverter.cs         # Bounded LRU Win32 app icon extractor
│   ├── GlyphToGeometryConverter.cs # Bold WPF vector geometries for nav items
│   └── SafetyBrushConverter.cs     # Safety & Drive Tree tag badge brushes
├── Helpers/
│   ├── MemoryManager.cs            # GC / LOH compaction & working set trimmer
│   ├── NativeWindowHelper.cs       # Windows 11 DWM dark title bar & corners
│   └── NavIcon.cs                  # Attached icon properties for NavRail
├── Models/
│   ├── AppSettings.cs              # Settings model (%LocalAppData%\...\settings.json)
│   ├── DriveTreeNode.cs            # Hierarchical folder tree view model
│   ├── ScanModels.cs               # CleanupCandidate, InstalledAppInfo, results
│   └── ScanReport.cs               # CachedScanReport JSON contract
├── Services/
│   ├── AppUpdateService.cs         # Local SafeDriveCleanerSetup-*.exe version check
│   ├── CleanupAnalysisService.cs   # Confirmation-gated deletion executor
│   ├── DriveTreeScannerService.cs  # Recursive C: structure + bloat & overlap audit
│   ├── DuplicateFinderService.cs   # Byte-size + SHA-256 duplicate detector
│   ├── FileSystemHelper.cs         # Reparse-safe sizing, recycle bin, admin elevation
│   ├── LargeFilesAndOverviewScanner.cs # Targeted >=50MB scanner + overview sizing
│   ├── SafeCacheScanner.cs         # Safe temp/browser/dev cache & old SDK scanner
│   ├── ScanReportService.cs        # Persistent startup report cache + pruning
│   ├── SettingsService.cs          # JSON settings persistence
│   ├── TrayService.cs              # WinForms NotifyIcon + WPF flyout host
│   └── UninstalledAppDetector.cs   # App inventory, leftovers & matched setup EXEs
├── Views/
│   ├── ConfirmationDialog.xaml(.cs)
│   ├── NoticeDialog.xaml(.cs)
│   └── TrayFlyoutWindow.xaml(.cs)
├── installer/
│   └── SafeDriveCleaner.iss        # Inno Setup 7 Next->Next wizard script
├── Step-by-step installer/
│   └── SafeDriveCleanerSetup-3.0.0.exe
├── SafeDriveCleaner.Tests/         # xUnit unit tests (33 tests)
├── App.xaml / App.xaml.cs          # Theme tokens, styles & --verify entrypoint
├── MainWindow.xaml / .xaml.cs      # Main Windows 11 UI shell & view logic
└── SafeDriveCleaner.csproj
```

---

## Build, Test & Installer Packaging

### Prerequisites
- **.NET 10 SDK (`net10.0-windows`)**
- **Inno Setup 7** (`ISCC.exe`) for compiling the Windows step-by-step installer

### Commands

```powershell
# 1. Restore & run unit tests (disable-parallel avoids NuGet lock races)
dotnet restore --disable-parallel
dotnet test .\SafeDriveCleaner.Tests\SafeDriveCleaner.Tests.csproj -c Release --no-restore --verbosity normal

# 2. Publish single-file Windows x64 executable
dotnet publish .\SafeDriveCleaner.csproj -c Release -r win-x64 --self-contained false --no-restore -o .\publish

# 3. Run headless scanner verification
.\publish\SafeDriveCleaner.exe --verify

# 4. Build the Next -> Next step-by-step setup executable
& "C:\Users\Beatz-Elitzz\AppData\Local\Programs\Inno Setup 7\ISCC.exe" .\installer\SafeDriveCleaner.iss
```

### Installer Output
- **Project Installer**: `Step-by-step installer\SafeDriveCleanerSetup-3.3.6.exe`
- **Desktop Installer**: `C:\Users\Beatz-Elitzz\Desktop\Step-by-step installer\SafeDriveCleanerSetup-3.3.6.exe`
- **Wizard Flow (`SafeDriveCleaner.iss`)**: Welcome (with custom sidebar graphic) → Destination Folder → Start Menu Folder → Desktop Shortcut Task → Ready to Install → Progress → Completion.
