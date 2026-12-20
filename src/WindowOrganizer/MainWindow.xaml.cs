using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Automation;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Screen = System.Windows.Forms.Screen;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Panel = System.Windows.Controls.Panel;
using Cursors = System.Windows.Input.Cursors;
using ComboBox = System.Windows.Controls.ComboBox;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace WindowOrganizer;

public partial class MainWindow : Window
{
    private const uint DwmaBorderColor = 34;
    private const uint DwmaCaptionColor = 35;
    private const uint DwmaTextColor = 36;
    private const uint DwmaUseImmersiveDarkMode = 20;
    private const uint DwmaUseImmersiveDarkModeLegacy = 19;

    private readonly ObservableCollection<LayoutProfile> _profiles = [];
    private readonly List<AppChoice> _installedApps = [];
    private readonly HashSet<LayoutProfile> _unsavedNewProfiles = [];
    private readonly string _profilePath = AppDataPaths.ProfilesPath;
    private readonly string _settingsPath = AppDataPaths.SettingsPath;
    private LayoutProfile? _currentProfile;
    private WindowSlot? _selectedSlot;
    private bool _updatingControls;
    private bool _updatingRegionPicker;
    private bool _updatingLayerPicker;
    private bool _loadingApps;
    private string _appearanceMode = "System";
    private string _statusMessage = "Ready";
    private string _savedProfileSnapshot = "";

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ApplyWindowChromeTheme(IsLightTheme());
        ProfileList.ItemsSource = _profiles;
        LoadAppearanceSettings();
        LoadProfiles();
        LoadDisplays();
        ProfileList.SelectedIndex = _profiles.Count > 0 ? 0 : -1;
        Loaded += async (_, _) => await RefreshInstalledAppsAsync();
    }

    private void LoadAppearanceSettings()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var settings = JsonSerializer.Deserialize<AppearanceSettings>(File.ReadAllText(_settingsPath));
                if (settings?.Theme is "System" or "Light" or "Dark")
                    _appearanceMode = settings.Theme;
            }
        }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
            SetStatus($"Could not load appearance settings: {exception.Message}");
        }

        _updatingControls = true;
        AppearancePicker.SelectedIndex = _appearanceMode switch
        {
            "Light" => 1,
            "Dark" => 2,
            _ => 0
        };
        _updatingControls = false;
        ApplyTheme();

        SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;
        Closed += (_, _) => SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;
    }

    private void AppearancePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingControls || AppearancePicker.SelectedItem is not ComboBoxItem item ||
            item.Tag is not string mode)
            return;

        _appearanceMode = mode;
        ApplyTheme();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(new AppearanceSettings { Theme = mode }));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Could not save appearance setting: {exception.Message}");
        }
    }

    private void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_appearanceMode == "System")
            Dispatcher.BeginInvoke(new Action(ApplyTheme));
    }

    private void ApplyTheme()
    {
        var isLight = IsLightTheme();
        var palette = isLight
            ? new Dictionary<string, string>
            {
                ["AppBackgroundBrush"] = "#F5F5F5",
                ["SurfaceBrush"] = "#FFFFFF",
                ["InputBrush"] = "#FFFFFF",
                ["PrimaryTextBrush"] = "#242424",
                ["SecondaryTextBrush"] = "#616161",
                ["BorderBrush"] = "#D6D6D6",
                ["SidebarBrush"] = "#F0F0F0",
                ["SidebarTextBrush"] = "#242424",
                ["SidebarMutedBrush"] = "#616161",
                ["SidebarItemBrush"] = "#E5E5E5",
                ["SidebarHoverBrush"] = "#EAEAEA",
                ["AccentBrush"] = "#0067C0",
                ["AccentTextBrush"] = "#FFFFFF",
                ["PreviewSurfaceBrush"] = "#EEEEEE",
                ["PreviewScreenBrush"] = "#E5E5E5",
                ["WindowSlotBrush"] = "#FAFAFA",
                ["WindowSlotSelectedBrush"] = "#F0F4F7",
                ["SlotTitleBrush"] = "#242424",
                ["SlotMetaBrush"] = "#616161",
                ["StatusBrush"] = "#616161"
            }
            : new Dictionary<string, string>
            {
                ["AppBackgroundBrush"] = "#202020",
                ["SurfaceBrush"] = "#202020",
                ["InputBrush"] = "#303030",
                ["PrimaryTextBrush"] = "#FFFFFF",
                ["SecondaryTextBrush"] = "#B0B0B0",
                ["BorderBrush"] = "#414141",
                ["SidebarBrush"] = "#191919",
                ["SidebarTextBrush"] = "#FFFFFF",
                ["SidebarMutedBrush"] = "#B0B0B0",
                ["SidebarItemBrush"] = "#303030",
                ["SidebarHoverBrush"] = "#383838",
                ["AccentBrush"] = "#60CDFF",
                ["AccentTextBrush"] = "#003E5C",
                ["PreviewSurfaceBrush"] = "#2B2B2B",
                ["PreviewScreenBrush"] = "#202020",
                ["WindowSlotBrush"] = "#2B2B2B",
                ["WindowSlotSelectedBrush"] = "#333333",
                ["SlotTitleBrush"] = "#FFFFFF",
                ["SlotMetaBrush"] = "#B0B0B0",
                ["StatusBrush"] = "#B0B0B0"
            };

        foreach (var (key, value) in palette)
            Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));

        ApplyWindowChromeTheme(isLight);
        DrawLayout();
    }

    private bool IsLightTheme()
    {
        return _appearanceMode == "Light" ||
               (_appearanceMode == "System" && IsSystemLightTheme());
    }

    private void ApplyWindowChromeTheme(bool isLight)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
            return;

        var captionColor = ToColorRef(((SolidColorBrush)Resources["AppBackgroundBrush"]).Color);
        var textColor = ToColorRef(((SolidColorBrush)Resources["PrimaryTextBrush"]).Color);
        var borderColor = ToColorRef(((SolidColorBrush)Resources["BorderBrush"]).Color);
        var captionResult = DwmSetWindowAttribute(handle, DwmaCaptionColor, ref captionColor, sizeof(uint));
        var textResult = DwmSetWindowAttribute(handle, DwmaTextColor, ref textColor, sizeof(uint));
        var borderResult = DwmSetWindowAttribute(handle, DwmaBorderColor, ref borderColor, sizeof(uint));
        if (captionResult == 0 && textResult == 0 && borderResult == 0)
            return;

        var useDarkMode = isLight ? 0u : 1u;
        if (DwmSetWindowAttribute(handle, DwmaUseImmersiveDarkMode, ref useDarkMode, sizeof(uint)) != 0)
            DwmSetWindowAttribute(handle, DwmaUseImmersiveDarkModeLegacy, ref useDarkMode, sizeof(uint));
    }

    private static uint ToColorRef(Color color)
    {
        return (uint)(color.R | color.G << 8 | color.B << 16);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, uint attribute, ref uint value, uint valueSize);

    private static bool IsSystemLightTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is not int lightTheme || lightTheme != 0;
    }

    private void LoadProfiles()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_profilePath)!);
        if (!File.Exists(_profilePath))
        {
            var seedPath = Path.Combine(AppContext.BaseDirectory, "default-profiles.json");
            if (File.Exists(seedPath))
                File.Copy(seedPath, _profilePath);
        }

        if (File.Exists(_profilePath))
        {
            try
            {
                var store = JsonSerializer.Deserialize<ProfileStore>(File.ReadAllText(_profilePath));
                if (store?.Profiles is { Count: > 0 })
                {
                    foreach (var profile in store.Profiles)
                    {
                        if (profile.Windows.Count == 5 && profile.Windows.All(window => !window.IsFloating))
                        {
                            profile.Windows[^1].IsFloating = true;
                            profile.Windows[^1].Layer = 1;
                        }
                        foreach (var floatingWindow in profile.Windows.Where(window => window.IsFloating))
                            floatingWindow.Layer = Math.Clamp(floatingWindow.Layer, 1, 4);
                        _profiles.Add(profile);
                    }
                }
            }
            catch (JsonException ex)
            {
                SetStatus($"Could not read profiles.json: {ex.Message}");
            }
        }

        if (_profiles.Count == 0)
        {
            var profile = new LayoutProfile { Name = "My workspace" };
            _profiles.Add(profile);
            _unsavedNewProfiles.Add(profile);
        }
    }

    private void LoadDisplays()
    {
        var displays = Screen.AllScreens.Select(screen => new DisplayChoice(
            screen.DeviceName,
            $"{(screen.Primary ? "Primary" : "Display")} - {screen.Bounds.Width} x {screen.Bounds.Height}",
            screen.WorkingArea.Width,
            screen.WorkingArea.Height)).ToList();

        DisplayPicker.ItemsSource = displays;
        var preferred = _currentProfile?.DisplayDeviceName;
        DisplayPicker.SelectedItem = displays.FirstOrDefault(display => display.DeviceName == preferred)
                                     ?? displays.FirstOrDefault(display => Screen.PrimaryScreen?.DeviceName == display.DeviceName)
                                     ?? displays.FirstOrDefault();
        DrawLayout();
    }

    private async void RefreshAppsButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshInstalledAppsAsync();
    }

    private async Task RefreshInstalledAppsAsync()
    {
        if (_loadingApps)
            return;

        _loadingApps = true;
        RefreshAppsButton.IsEnabled = false;
        SetStatus("Loading installed apps...");
        try
        {
            var apps = await RunOnStaThreadAsync(AppCatalog.GetInstalledApps);
            _installedApps.Clear();
            _installedApps.AddRange(apps);
            SetStatus($"Found {_installedApps.Count} installed apps.");
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetStatus($"Could not load installed apps: {exception.Message}");
        }
        finally
        {
            _loadingApps = false;
            RefreshAppsButton.IsEnabled = true;
            DrawLayout();
        }
    }

    private static Task<T> RunOnStaThreadAsync<T>(Func<T> action)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                completion.SetResult(action());
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        })
        {
            IsBackground = true,
            Name = "Installed app discovery"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private void ProfileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingControls || ProfileList.SelectedItem is not LayoutProfile profile)
            return;
        if (ReferenceEquals(profile, _currentProfile))
            return;

        if (_currentProfile is { } previousProfile && HasUnsavedChanges())
        {
            var answer = System.Windows.MessageBox.Show(
                $"Save changes to '{previousProfile.Name}' before switching profiles?",
                "Unsaved changes",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel)
            {
                RestoreProfileSelection(previousProfile);
                return;
            }

            if (answer == MessageBoxResult.Yes)
            {
                if (!TrySaveCurrentProfile())
                {
                    RestoreProfileSelection(previousProfile);
                    return;
                }
                SaveProfiles();
            }
            else if (_unsavedNewProfiles.Remove(previousProfile))
            {
                _updatingControls = true;
                _profiles.Remove(previousProfile);
                if (_profiles.Contains(profile))
                    ProfileList.SelectedItem = profile;
                _updatingControls = false;
            }
            else
            {
                RestoreProfile(previousProfile, _savedProfileSnapshot);
            }
        }

        _currentProfile = profile;
        _savedProfileSnapshot = SerializeProfile(profile);
        NormalizeTiledLayout(profile);
        _selectedSlot = null;
        _updatingControls = true;
        ProfileNameBox.Text = profile.Name;
        DisplayPicker.SelectedValue = profile.DisplayDeviceName;
        _updatingControls = false;
        LoadDisplays();
        DrawLayout();
    }

    private void RestoreProfileSelection(LayoutProfile profile)
    {
        _updatingControls = true;
        ProfileList.SelectedItem = profile;
        _updatingControls = false;
    }

    private void RestoreProfile(LayoutProfile profile, string snapshot)
    {
        var savedProfile = JsonSerializer.Deserialize<LayoutProfile>(snapshot);
        if (savedProfile is null)
            throw new JsonException("The saved profile snapshot could not be restored.");

        profile.Name = savedProfile.Name;
        profile.ThreeSplitSide = savedProfile.ThreeSplitSide;
        profile.FourSplitPreset = savedProfile.FourSplitPreset;
        profile.DisplayDeviceName = savedProfile.DisplayDeviceName;
        profile.Windows.Clear();
        foreach (var window in savedProfile.Windows)
            profile.Windows.Add(window);
        ProfileList.Items.Refresh();
        _selectedSlot = null;
    }

    private void AddWindowButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentProfile is null)
            return;
        var tiledCount = _currentProfile.Windows.Count(window => !window.IsFloating);
        if (tiledCount >= 4 || _currentProfile.Windows.Count >= 8)
        {
            SetStatus("A profile supports up to four tiled windows and four floating windows.");
            return;
        }

        var slot = new WindowSlot();
        _currentProfile.Windows.Add(slot);
        InitializeTiledLayout(_currentProfile);
        _selectedSlot = slot;
        DrawLayout();
        SetStatus($"Tiled window {tiledCount + 1} added. Choose its app from the window's dropdown.");
    }

    private void AddFloatingButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentProfile is null)
            return;
        var floatingCount = _currentProfile.Windows.Count(window => window.IsFloating);
        if (floatingCount >= 4 || _currentProfile.Windows.Count >= 8)
        {
            SetStatus("A profile supports up to four tiled windows and four floating windows.");
            return;
        }

        var slot = new WindowSlot
        {
            IsFloating = true,
            Layer = floatingCount + 1,
            Left = 0.18 + (floatingCount * 0.1),
            Top = 0.16 + (floatingCount * 0.08),
            Width = 0.4,
            Height = 0.48
        };
        _currentProfile.Windows.Add(slot);
        _selectedSlot = slot;
        DrawLayout();
        SetStatus($"Floating window added on Layer {slot.Layer}. Use its Move and resize handles.");
    }

    private void RemoveWindowButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentProfile is null || _selectedSlot is null)
        {
            SetStatus("Select a window in the preview first.");
            return;
        }

        var removedFloating = _selectedSlot.IsFloating;
        _currentProfile.Windows.Remove(_selectedSlot);
        _selectedSlot = null;
        var remainingTiles = _currentProfile.Windows.Where(window => !window.IsFloating).ToList();
        if (!removedFloating && remainingTiles.Count > 0)
            InitializeTiledLayout(_currentProfile);
        DrawLayout();
        SetStatus("Window removed. Save the profile to keep this change.");
    }

    private void NewProfileButton_Click(object sender, RoutedEventArgs e)
    {
        var profile = new LayoutProfile { Name = GetUniqueName("New profile") };
        _profiles.Add(profile);
        _unsavedNewProfiles.Add(profile);
        ProfileList.SelectedItem = profile;
        ProfileNameBox.Focus();
        ProfileNameBox.SelectAll();
        SetStatus("New profile created. Name it, add windows, and save.");
    }

    private void ProfileList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var element = e.OriginalSource as DependencyObject;
        while (element is not null and not ListBoxItem)
            element = VisualTreeHelper.GetParent(element);

        if (element is ListBoxItem item)
        {
            item.IsSelected = true;
            item.Focus();
            item.ContextMenu ??= CreateProfileContextMenu();
        }
    }

    private System.Windows.Controls.ContextMenu CreateProfileContextMenu()
    {
        var menu = new System.Windows.Controls.ContextMenu();
        var rename = new System.Windows.Controls.MenuItem { Header = "Rename" };
        rename.Click += RenameProfileMenuItem_Click;
        var duplicate = new System.Windows.Controls.MenuItem { Header = "Duplicate" };
        duplicate.Click += DuplicateProfileButton_Click;
        var delete = new System.Windows.Controls.MenuItem { Header = "Delete" };
        delete.Click += DeleteProfileButton_Click;
        menu.Items.Add(rename);
        menu.Items.Add(duplicate);
        menu.Items.Add(new Separator());
        menu.Items.Add(delete);
        return menu;
    }

    private void RenameProfileMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_currentProfile is null)
            return;

        ProfileNameBox.Focus();
        ProfileNameBox.SelectAll();
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S)
        {
            SaveButton_Click(SaveButton, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.F2 && _currentProfile is not null)
        {
            RenameProfileMenuItem_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void ProfileNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            SaveButton_Click(SaveButton, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _currentProfile is not null)
        {
            _updatingControls = true;
            ProfileNameBox.Text = _currentProfile.Name;
            _updatingControls = false;
            UpdateStatusBar();
            e.Handled = true;
        }
    }

    private void ProfileNameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateProfileNameBoxWidth();
        if (!_updatingControls)
            UpdateStatusBar();
    }

    private void UpdateProfileNameBoxWidth()
    {
        if (ProfileNameBox is null)
            return;

        var measureText = new TextBlock
        {
            Text = string.IsNullOrEmpty(ProfileNameBox.Text) ? " " : ProfileNameBox.Text,
            FontFamily = ProfileNameBox.FontFamily,
            FontSize = ProfileNameBox.FontSize,
            FontWeight = ProfileNameBox.FontWeight
        };
        measureText.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        ProfileNameBox.Width = Math.Clamp(measureText.DesiredSize.Width + 8, 40, 360);
    }

    private void DuplicateProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentProfile is null)
            return;

        var copy = new LayoutProfile
        {
            Name = GetUniqueName($"{_currentProfile.Name} Copy"),
            ThreeSplitSide = _currentProfile.ThreeSplitSide,
            FourSplitPreset = _currentProfile.FourSplitPreset,
            DisplayDeviceName = _currentProfile.DisplayDeviceName,
            Windows = new ObservableCollection<WindowSlot>(
                _currentProfile.Windows.Select(slot => slot.Copy()))
        };
        _profiles.Add(copy);
        _unsavedNewProfiles.Add(copy);
        ProfileList.SelectedItem = copy;
        SetStatus("Profile duplicated. Save to persist the copy.");
    }

    private void DeleteProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentProfile is null)
            return;
        if (_profiles.Count == 1)
        {
            SetStatus("At least one profile must remain.");
            return;
        }

        var answer = System.Windows.MessageBox.Show(
            $"Delete profile '{_currentProfile.Name}'?",
            "Delete profile",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
            return;

        var index = ProfileList.SelectedIndex;
        _unsavedNewProfiles.Remove(_currentProfile);
        _profiles.Remove(_currentProfile);
        ProfileList.SelectedIndex = Math.Min(index, _profiles.Count - 1);
        SaveProfiles();
        SetStatus("Profile deleted.");
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TrySaveCurrentProfile())
            return;
        SaveProfiles();
        SetStatus($"Saved '{_currentProfile!.Name}'.");
    }

    private void ApplyButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TrySaveCurrentProfile())
            return;
        SaveProfiles();
        var display = DisplayPicker.SelectedItem as DisplayChoice;
        if (display is null)
        {
            SetStatus("No display is available.");
            return;
        }
        if (_currentProfile!.Windows.Count == 0)
        {
            SetStatus("Add at least one window before applying this profile.");
            return;
        }

        var screen = Screen.AllScreens.FirstOrDefault(item => item.DeviceName == display.DeviceName);
        if (screen is null)
        {
            SetStatus("The selected display is no longer available.");
            return;
        }

        var workArea = screen.WorkingArea;
        var usedWindows = new HashSet<IntPtr>();
        var runningWindows = WindowPositioner.GetOpenWindows();
        var results = new List<PlacementResult>();
        var windows = _currentProfile!.Windows.Where(window => !window.IsFloating)
            .Concat(_currentProfile.Windows.Where(window => window.IsFloating)
                .OrderByDescending(window => Math.Clamp(window.Layer, 1, 4)))
            .ToList();
        foreach (var slot in windows)
        {
            var bounds = GetSlotBounds(_currentProfile, slot);
            var rect = new System.Drawing.Rectangle(
                workArea.Left + (int)Math.Round(workArea.Width * bounds.Left),
                workArea.Top + (int)Math.Round(workArea.Height * bounds.Top),
                (int)Math.Round(workArea.Width * bounds.Width),
                (int)Math.Round(workArea.Height * bounds.Height));
            var result = WindowPositioner.Position(slot, rect, usedWindows, runningWindows);
            results.Add(result);
        }

        var failures = results.Where(result => !result.Success && !result.Skipped).ToList();
        var skipped = results.Count(result => result.Skipped);
        var placed = results.Count(result => result.Success && !result.Skipped);
        if (failures.Count > 0)
            SetStatus($"Applied {placed}; skipped {skipped}; {string.Join("  •  ", failures.Select(result => result.Message))}");
        else if (placed == 0)
            SetStatus($"No apps in '{_currentProfile.Name}' are currently running. Nothing was moved.");
        else
            SetStatus($"Applied '{_currentProfile.Name}' to {placed} window(s); skipped {skipped} without an available open window.");
    }

    private void QuickLayoutPreset_Click(object sender, RoutedEventArgs e)
    {
        if (_currentProfile is null || sender is not System.Windows.Controls.Button { Tag: string preset })
            return;

        var tiledCount = _currentProfile.Windows.Count(window => !window.IsFloating);
        if (tiledCount == 3)
            _currentProfile.ThreeSplitSide = preset;
        else if (tiledCount == 4)
            _currentProfile.FourSplitPreset = preset;
        else
            return;

        InitializeTiledLayout(_currentProfile);
        DrawLayout();
        SetStatus($"{tiledCount}-window arrangement updated. Save the profile to keep the change.");
    }

    private void LegacyThreePresetMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_currentProfile is null || sender is not System.Windows.Controls.MenuItem { Tag: string preset })
            return;

        _currentProfile.ThreeSplitSide = preset;
        InitializeTiledLayout(_currentProfile);
        DrawLayout();
        SetStatus("Three-window arrangement updated. Save the profile to keep the change.");
    }

    private void ThreeMorePresetsButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { ContextMenu: { } menu })
        {
            menu.PlacementTarget = (UIElement)sender;
            menu.IsOpen = true;
        }
    }

    private void DisplayPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingControls || _currentProfile is null || DisplayPicker.SelectedItem is not DisplayChoice display)
            return;

        _currentProfile.DisplayDeviceName = display.DeviceName;
        DrawLayout();
    }

    private void SaveProfiles()
    {
        var store = new ProfileStore { Profiles = _profiles.ToList() };
        var json = JsonSerializer.Serialize(store, new JsonSerializerOptions { WriteIndented = true });
        Directory.CreateDirectory(Path.GetDirectoryName(_profilePath)!);
        File.WriteAllText(_profilePath, json);
        _unsavedNewProfiles.Clear();
        if (_currentProfile is not null)
            _savedProfileSnapshot = SerializeProfile(_currentProfile);
    }

    private bool TrySaveCurrentProfile()
    {
        if (_currentProfile is null)
        {
            SetStatus("Select a profile first.");
            return false;
        }

        var name = ProfileNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            SetStatus("Profile name cannot be empty.");
            return false;
        }
        if (_profiles.Any(profile => !ReferenceEquals(profile, _currentProfile) &&
                                     string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            SetStatus("A profile with that name already exists.");
            return false;
        }

        _currentProfile.Name = name;
        ProfileList.Items.Refresh();
        if (DisplayPicker.SelectedItem is DisplayChoice display)
            _currentProfile.DisplayDeviceName = display.DeviceName;
        return true;
    }

    private string GetUniqueName(string baseName)
    {
        var name = baseName;
        var suffix = 2;
        while (_profiles.Any(profile => string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase)))
            name = $"{baseName} {suffix++}";
        return name;
    }

    private void DrawLayout()
    {
        if (ScreenCanvas is null)
            return;
        ScreenCanvas.Children.Clear();
        if (_currentProfile is null)
            return;

        var display = DisplayPicker.SelectedItem as DisplayChoice;
        var screenWidth = Math.Max(1, display?.Width ?? 16);
        var screenHeight = Math.Max(1, display?.Height ?? 9);
        const double canvasWidth = 800;
        var canvasHeight = canvasWidth * screenHeight / screenWidth;
        ScreenCanvas.Width = canvasWidth;
        ScreenCanvas.Height = canvasHeight;
        ScreenSizeText.Text = $"Work area: {screenWidth} x {screenHeight}";

        var tileIndex = 0;
        var tileCards = new Dictionary<WindowSlot, Border>();
        foreach (var slot in _currentProfile.Windows)
        {
            var isFloating = slot.IsFloating;
            var index = isFloating ? 4 : tileIndex++;
            var bounds = GetSlotBounds(_currentProfile, slot);

            var card = CreateSlotCard(slot, index, isFloating, bounds);
            card.Width = Math.Max(1, canvasWidth * bounds.Width);
            card.Height = Math.Max(1, canvasHeight * bounds.Height);
            Canvas.SetLeft(card, Math.Clamp(canvasWidth * bounds.Left, 0, canvasWidth - card.Width));
            Canvas.SetTop(card, Math.Clamp(canvasHeight * bounds.Top, 0, canvasHeight - card.Height));
            Panel.SetZIndex(card, isFloating
                ? (ReferenceEquals(slot, _selectedSlot) ? 1000 : 100 + (5 - Math.Clamp(slot.Layer, 1, 4)))
                : index);
            ScreenCanvas.Children.Add(card);
            if (!isFloating)
                tileCards.Add(slot, card);
        }

        AddTileDividers(tileCards);

        if (_currentProfile.Windows.Count == 0)
        {
            var hint = new TextBlock
            {
                Text = "Add a tiled window to start",
                Foreground = (Brush)Resources["SecondaryTextBrush"],
                FontSize = 18,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            ScreenCanvas.Children.Add(hint);
        }

        var tiledCount = _currentProfile.Windows.Count(window => !window.IsFloating);
        ThreePresetPanel.Visibility = tiledCount == 3 ? Visibility.Visible : Visibility.Collapsed;
        FourPresetPanel.Visibility = tiledCount == 4 ? Visibility.Visible : Visibility.Collapsed;
        UpdateQuickLayoutPresetSelection(tiledCount);
        RemoveWindowButton.IsEnabled = _selectedSlot is not null &&
                                       _currentProfile.Windows.Contains(_selectedSlot);
        AddWindowButton.IsEnabled = tiledCount < 4 && _currentProfile.Windows.Count < 8;
        AddFloatingButton.IsEnabled =
            _currentProfile.Windows.Count(window => window.IsFloating) < 4 &&
            _currentProfile.Windows.Count < 8;
        UpdateSelectionPanel();
        UpdateStatusBar();
    }

    private void UpdateQuickLayoutPresetSelection(int tiledCount)
    {
        var selectedPreset = tiledCount switch
        {
            3 => _currentProfile?.ThreeSplitSide,
            4 => _currentProfile?.FourSplitPreset,
            _ => null
        };
        System.Windows.Controls.Button[] presetButtons =
        [
            ThreeRightPresetButton,
            ThreeLeftPresetButton,
            ThreeColumnsPresetButton,
            FourGridPresetButton,
            FourCenterPresetButton,
            FourLeftPresetButton,
            FourRightPresetButton
        ];

        foreach (var button in presetButtons)
        {
            var isSelected = Equals(button.Tag, selectedPreset);
            button.BorderBrush = (Brush)Resources[isSelected ? "AccentBrush" : "BorderBrush"];
            button.BorderThickness = new Thickness(isSelected ? 2 : 1);
            button.Background = (Brush)Resources[isSelected ? "WindowSlotSelectedBrush" : "SurfaceBrush"];
        }

        var legacyPresetSelected = tiledCount == 3 && selectedPreset is "Top" or "Bottom";
        ThreeMorePresetsButton.BorderBrush = (Brush)Resources[legacyPresetSelected ? "AccentBrush" : "BorderBrush"];
        ThreeMorePresetsButton.BorderThickness = new Thickness(legacyPresetSelected ? 2 : 1);
        ThreeMorePresetsButton.Background = (Brush)Resources[legacyPresetSelected ? "WindowSlotSelectedBrush" : "SurfaceBrush"];
    }

    private void AddTileDividers(IReadOnlyDictionary<WindowSlot, Border> tileCards)
    {
        var slots = tileCards.Keys.ToList();
        var verticalEdges = new List<TileEdge>();
        var horizontalEdges = new List<TileEdge>();
        const double edgeTolerance = 0.00001;

        for (var firstIndex = 0; firstIndex < slots.Count; firstIndex++)
        {
            var first = slots[firstIndex];
            var firstRight = first.Left + first.Width;
            var firstBottom = first.Top + first.Height;
            for (var secondIndex = firstIndex + 1; secondIndex < slots.Count; secondIndex++)
            {
                var second = slots[secondIndex];
                var secondRight = second.Left + second.Width;
                var secondBottom = second.Top + second.Height;
                var overlapTop = Math.Max(first.Top, second.Top);
                var overlapBottom = Math.Min(firstBottom, secondBottom);
                if (overlapBottom - overlapTop > edgeTolerance)
                {
                    if (Math.Abs(firstRight - second.Left) <= edgeTolerance)
                        verticalEdges.Add(new TileEdge(first, second, firstRight, overlapTop, overlapBottom));
                    else if (Math.Abs(secondRight - first.Left) <= edgeTolerance)
                        verticalEdges.Add(new TileEdge(second, first, secondRight, overlapTop, overlapBottom));
                }

                var overlapLeft = Math.Max(first.Left, second.Left);
                var overlapRight = Math.Min(firstRight, secondRight);
                if (overlapRight - overlapLeft > edgeTolerance)
                {
                    if (Math.Abs(firstBottom - second.Top) <= edgeTolerance)
                        horizontalEdges.Add(new TileEdge(first, second, firstBottom, overlapLeft, overlapRight));
                    else if (Math.Abs(secondBottom - first.Top) <= edgeTolerance)
                        horizontalEdges.Add(new TileEdge(second, first, secondBottom, overlapLeft, overlapRight));
                }
            }
        }

        foreach (var group in GroupTouchingEdges(verticalEdges))
            AddVerticalDivider(group);
        foreach (var group in GroupTouchingEdges(horizontalEdges))
            AddHorizontalDivider(group);
    }

    private static IEnumerable<List<TileEdge>> GroupTouchingEdges(IEnumerable<TileEdge> edges)
    {
        foreach (var coordinateGroup in edges.GroupBy(edge => Math.Round(edge.Coordinate, 6)))
        {
            List<TileEdge>? current = null;
            var currentEnd = 0d;
            foreach (var edge in coordinateGroup.OrderBy(edge => edge.Start))
            {
                if (current is null || edge.Start > currentEnd + 0.00001)
                {
                    if (current is not null)
                        yield return current;
                    current = [];
                    currentEnd = edge.End;
                }
                else
                {
                    currentEnd = Math.Max(currentEnd, edge.End);
                }

                current.Add(edge);
            }

            if (current is not null)
                yield return current;
        }
    }

    private void AddVerticalDivider(IReadOnlyList<TileEdge> edges)
    {
        var coordinate = edges[0].Coordinate;
        var start = edges.Min(edge => edge.Start);
        var end = edges.Max(edge => edge.End);
        var before = edges.Select(edge => edge.Before).Distinct().ToList();
        var after = edges.Select(edge => edge.After).Distinct().ToList();
        var divider = new Thumb
        {
            Width = 14,
            Height = Math.Max(1, ScreenCanvas.Height * (end - start)),
            Tag = "Vertical",
            Cursor = Cursors.SizeWE,
            ToolTip = "Drag to resize adjacent windows",
            Style = (Style)Resources["TileDividerStyle"]
        };
        AutomationProperties.SetName(divider, "Resize vertical window split");
        Canvas.SetLeft(divider, ScreenCanvas.Width * coordinate - divider.Width / 2);
        Canvas.SetTop(divider, ScreenCanvas.Height * start);
        Panel.SetZIndex(divider, 21);
        var dragStart = new System.Windows.Point();
        var initialBeforeWidths = before.ToDictionary(slot => slot, slot => slot.Width);
        var initialAfter = after.ToDictionary(slot => slot, slot => (slot.Left, slot.Width));
        divider.DragStarted += (_, _) => dragStart = Mouse.GetPosition(ScreenCanvas);
        divider.DragDelta += (_, _) =>
        {
            var minimumChange = before.Max(slot => 0.16 - initialBeforeWidths[slot]);
            var maximumChange = after.Min(slot => initialAfter[slot].Width - 0.16);
            if (minimumChange > maximumChange)
                return;
            var pointer = Mouse.GetPosition(ScreenCanvas);
            var requestedChange = (pointer.X - dragStart.X) / ScreenCanvas.Width;
            var change = Math.Clamp(requestedChange, minimumChange, maximumChange);
            foreach (var slot in before)
                slot.Width = initialBeforeWidths[slot] + change;
            foreach (var slot in after)
            {
                slot.Left = initialAfter[slot].Left + change;
                slot.Width = initialAfter[slot].Width - change;
            }
            Canvas.SetLeft(divider, ScreenCanvas.Width * (coordinate + change) - divider.Width / 2);
            UpdateTileCardPositions();
        };
        divider.DragCompleted += (_, _) => DrawLayout();
        ScreenCanvas.Children.Add(divider);
    }

    private void AddHorizontalDivider(IReadOnlyList<TileEdge> edges)
    {
        var coordinate = edges[0].Coordinate;
        var start = edges.Min(edge => edge.Start);
        var end = edges.Max(edge => edge.End);
        var above = edges.Select(edge => edge.Before).Distinct().ToList();
        var below = edges.Select(edge => edge.After).Distinct().ToList();
        var divider = new Thumb
        {
            Width = Math.Max(1, ScreenCanvas.Width * (end - start)),
            Height = 14,
            Tag = "Horizontal",
            Cursor = Cursors.SizeNS,
            ToolTip = "Drag to resize adjacent windows",
            Style = (Style)Resources["TileDividerStyle"]
        };
        AutomationProperties.SetName(divider, "Resize horizontal window split");
        Canvas.SetLeft(divider, ScreenCanvas.Width * start);
        Canvas.SetTop(divider, ScreenCanvas.Height * coordinate - divider.Height / 2);
        Panel.SetZIndex(divider, 20);
        var dragStart = new System.Windows.Point();
        var initialAboveHeights = above.ToDictionary(slot => slot, slot => slot.Height);
        var initialBelow = below.ToDictionary(slot => slot, slot => (slot.Top, slot.Height));
        divider.DragStarted += (_, _) => dragStart = Mouse.GetPosition(ScreenCanvas);
        divider.DragDelta += (_, _) =>
        {
            var minimumChange = above.Max(slot => 0.16 - initialAboveHeights[slot]);
            var maximumChange = below.Min(slot => initialBelow[slot].Height - 0.16);
            if (minimumChange > maximumChange)
                return;
            var pointer = Mouse.GetPosition(ScreenCanvas);
            var requestedChange = (pointer.Y - dragStart.Y) / ScreenCanvas.Height;
            var change = Math.Clamp(requestedChange, minimumChange, maximumChange);
            foreach (var slot in above)
                slot.Height = initialAboveHeights[slot] + change;
            foreach (var slot in below)
            {
                slot.Top = initialBelow[slot].Top + change;
                slot.Height = initialBelow[slot].Height - change;
            }
            Canvas.SetTop(divider, ScreenCanvas.Height * (coordinate + change) - divider.Height / 2);
            UpdateTileCardPositions();
        };
        divider.DragCompleted += (_, _) => DrawLayout();
        ScreenCanvas.Children.Add(divider);
    }

    private void UpdateTileCardPositions()
    {
        if (_currentProfile is null)
            return;

        foreach (var card in ScreenCanvas.Children.OfType<Border>())
        {
            if (card.Tag is not WindowSlot slot)
                continue;
            var bounds = GetSlotBounds(_currentProfile, slot);
            card.Width = Math.Max(1, ScreenCanvas.Width * bounds.Width);
            card.Height = Math.Max(1, ScreenCanvas.Height * bounds.Height);
            Canvas.SetLeft(card, Math.Clamp(ScreenCanvas.Width * bounds.Left, 0, ScreenCanvas.Width - card.Width));
            Canvas.SetTop(card, Math.Clamp(ScreenCanvas.Height * bounds.Top, 0, ScreenCanvas.Height - card.Height));
            foreach (var text in FindTextBlocks(card).Where(text => Equals(text.Tag, "Bounds")))
                text.Text = FormatBounds(bounds);
        }

        UpdateSelectionPanel(refreshAppPicker: false);
        UpdateStatusBar();
    }

    private static IEnumerable<TextBlock> FindTextBlocks(DependencyObject parent)
    {
        if (parent is TextBlock textBlock)
            yield return textBlock;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            foreach (var descendant in FindTextBlocks(VisualTreeHelper.GetChild(parent, index)))
                yield return descendant;
        }
    }

    private Border CreateSlotCard(WindowSlot slot, int index, bool isFloating, NormalizedRect bounds)
    {
        var selected = ReferenceEquals(slot, _selectedSlot);
        var border = new Border
        {
            Background = (Brush)Resources[selected ? "WindowSlotSelectedBrush" : "WindowSlotBrush"],
            BorderBrush = (Brush)Resources[selected ? "AccentBrush" : "BorderBrush"],
            BorderThickness = new Thickness(selected ? 2 : 1),
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(10),
            Margin = new Thickness(0),
            Tag = slot
        };
        border.MouseLeftButtonDown += (_, e) =>
        {
            SelectSlot(slot, border);
        };
        border.AllowDrop = true;
        border.DragEnter += (_, e) =>
        {
            if (!HasAppDragData(e))
                return;
            if (!ReferenceEquals(e.Data.GetData(typeof(WindowSlot)), slot))
                SetSlotDropHighlight(border, true);
            e.Effects = System.Windows.DragDropEffects.Move;
            e.Handled = true;
        };
        border.DragOver += (_, e) =>
        {
            e.Effects = HasAppDragData(e)
                ? System.Windows.DragDropEffects.Move
                : System.Windows.DragDropEffects.None;
            e.Handled = true;
        };
        border.DragLeave += (_, _) => SetSlotDropHighlight(border, false);
        border.Drop += (_, e) =>
        {
            if (e.Data.GetData(typeof(WindowSlot)) is not WindowSlot sourceSlot ||
                ReferenceEquals(sourceSlot, slot))
                return;

            SwapAppAssignments(sourceSlot, slot);
            _selectedSlot = slot;
            DrawLayout();
            SetStatus("Applications swapped. Save the profile to keep the change.");
            e.Effects = System.Windows.DragDropEffects.Move;
            e.Handled = true;
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var indexBadge = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(2),
            Background = (Brush)Resources[selected ? "AccentBrush" : "PreviewSurfaceBrush"],
            Margin = new Thickness(0, 0, 7, 0),
            Tag = "RegionBadge",
            Child = new TextBlock
            {
                Text = isFloating ? "F" : (index + 1).ToString(CultureInfo.InvariantCulture),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)Resources[selected ? "AccentTextBrush" : "SlotTitleBrush"],
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        header.Children.Add(indexBadge);
        var title = new TextBlock
        {
            Text = isFloating ? "Floating window" : $"Window {index + 1}",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Resources["SlotTitleBrush"],
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(title, 1);
        header.Children.Add(title);
        if (isFloating)
        {
            var move = new Thumb
            {
                Tag = header,
                Cursor = Cursors.SizeAll,
                ToolTip = "Drag anywhere on this title bar to move the floating window",
                Style = (Style)Resources["FloatingTitleThumbStyle"]
            };
            AutomationProperties.SetName(move, "Move floating window");
            Grid.SetRow(move, 0);
            grid.Children.Add(move);
            var moveStart = new System.Windows.Point();
            var initialLeft = slot.Left;
            var initialTop = slot.Top;
            move.DragStarted += (_, _) =>
            {
                SelectSlot(slot, border);
                moveStart = Mouse.GetPosition(ScreenCanvas);
                initialLeft = slot.Left;
                initialTop = slot.Top;
            };
            move.DragDelta += (_, _) =>
            {
                var pointer = Mouse.GetPosition(ScreenCanvas);
                slot.Left = Math.Clamp(initialLeft + (pointer.X - moveStart.X) / ScreenCanvas.Width,
                    0, 1 - slot.Width);
                slot.Top = Math.Clamp(initialTop + (pointer.Y - moveStart.Y) / ScreenCanvas.Height,
                    0, 1 - slot.Height);
                UpdateTileCardPositions();
            };
        }
        else
        {
            grid.Children.Add(header);
        }
        var appName = new TextBlock
        {
            Text = GetWindowDisplayName(slot),
            FontSize = 14,
            Foreground = (Brush)Resources["SlotMetaBrush"],
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            MaxHeight = 42
        };
        var appContent = new StackPanel
        {
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            ToolTip = "Drag this app onto another window to swap assignments."
        };
        System.Windows.Automation.AutomationProperties.SetHelpText(
            appContent, "Drag this app onto another window to swap app assignments.");
        var dragStart = new System.Windows.Point();
        appContent.PreviewMouseLeftButtonDown += (_, e) => dragStart = e.GetPosition(appContent);
        appContent.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed)
                return;

            var position = e.GetPosition(appContent);
            if (Math.Abs(position.X - dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(position.Y - dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            var data = new System.Windows.DataObject(typeof(WindowSlot), slot);
            System.Windows.DragDrop.DoDragDrop(appContent, data, System.Windows.DragDropEffects.Move);
        };
        var appChoice = FindSavedAppChoice(slot, _installedApps);
        if (appChoice?.IconSource is { } icon)
        {
            appContent.Children.Add(new System.Windows.Controls.Image
            {
                Source = icon,
                Width = 40,
                Height = 40,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(0, 0, 0, 5)
            });
        }
        appContent.Children.Add(appName);
        Grid.SetRow(appContent, 1);
        grid.Children.Add(appContent);
        var dimensions = new TextBlock
        {
            Text = FormatBounds(bounds),
            FontSize = 12,
            Foreground = (Brush)Resources["SlotMetaBrush"],
            Margin = isFloating ? new Thickness(0) : new Thickness(0, 8, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Tag = "Bounds"
        };
        Grid.SetRow(dimensions, 2);
        grid.Children.Add(dimensions);

        if (isFloating)
        {
            AddFloatingResizeHandle(grid, slot, border, ResizeCorner.TopLeft,
                System.Windows.HorizontalAlignment.Left, VerticalAlignment.Top, Cursors.SizeNWSE);
            AddFloatingResizeHandle(grid, slot, border, ResizeCorner.TopRight,
                System.Windows.HorizontalAlignment.Right, VerticalAlignment.Top, Cursors.SizeNESW);
            AddFloatingResizeHandle(grid, slot, border, ResizeCorner.BottomLeft,
                System.Windows.HorizontalAlignment.Left, VerticalAlignment.Bottom, Cursors.SizeNESW);
            AddFloatingResizeHandle(grid, slot, border, ResizeCorner.BottomRight,
                System.Windows.HorizontalAlignment.Right, VerticalAlignment.Bottom, Cursors.SizeNWSE);
        }

        border.Child = grid;
        return border;
    }

    private void AddFloatingResizeHandle(
        Grid grid,
        WindowSlot slot,
        Border card,
        ResizeCorner corner,
        System.Windows.HorizontalAlignment horizontalAlignment,
        VerticalAlignment verticalAlignment,
        System.Windows.Input.Cursor cursor)
    {
        var handle = new Thumb
        {
            Cursor = cursor,
            ToolTip = $"Drag the {corner.ToString().ToLowerInvariant()} corner to resize",
            Style = (Style)Resources["ResizeCornerThumbStyle"],
            HorizontalAlignment = horizontalAlignment,
            VerticalAlignment = verticalAlignment,
            Margin = new Thickness(-10)
        };
        AutomationProperties.SetName(handle, $"Resize floating window from {corner} corner");
        Grid.SetRowSpan(handle, 3);
        grid.Children.Add(handle);

        var start = new System.Windows.Point();
        var initialLeft = slot.Left;
        var initialTop = slot.Top;
        var initialWidth = slot.Width;
        var initialHeight = slot.Height;
        handle.DragStarted += (_, _) =>
        {
            SelectSlot(slot, card);
            start = Mouse.GetPosition(ScreenCanvas);
            initialLeft = slot.Left;
            initialTop = slot.Top;
            initialWidth = slot.Width;
            initialHeight = slot.Height;
        };
        handle.DragDelta += (_, _) =>
        {
            var pointer = Mouse.GetPosition(ScreenCanvas);
            var deltaX = (pointer.X - start.X) / ScreenCanvas.Width;
            var deltaY = (pointer.Y - start.Y) / ScreenCanvas.Height;
            ResizeFloatingSlot(slot, corner, initialLeft, initialTop, initialWidth, initialHeight, deltaX, deltaY);
            UpdateTileCardPositions();
        };
    }

    private static void ResizeFloatingSlot(
        WindowSlot slot,
        ResizeCorner corner,
        double initialLeft,
        double initialTop,
        double initialWidth,
        double initialHeight,
        double deltaX,
        double deltaY)
    {
        const double minimumSize = 0.12;
        var initialRight = initialLeft + initialWidth;
        var initialBottom = initialTop + initialHeight;

        if (corner is ResizeCorner.TopLeft or ResizeCorner.BottomLeft)
        {
            slot.Left = Math.Clamp(initialLeft + deltaX, 0, initialRight - minimumSize);
            slot.Width = initialRight - slot.Left;
        }
        else
        {
            var right = Math.Clamp(initialRight + deltaX, initialLeft + minimumSize, 1);
            slot.Left = initialLeft;
            slot.Width = right - initialLeft;
        }

        if (corner is ResizeCorner.TopLeft or ResizeCorner.TopRight)
        {
            slot.Top = Math.Clamp(initialTop + deltaY, 0, initialBottom - minimumSize);
            slot.Height = initialBottom - slot.Top;
        }
        else
        {
            var bottom = Math.Clamp(initialBottom + deltaY, initialTop + minimumSize, 1);
            slot.Top = initialTop;
            slot.Height = bottom - initialTop;
        }
    }

    private static bool HasAppDragData(System.Windows.DragEventArgs e)
    {
        return e.Data.GetDataPresent(typeof(WindowSlot));
    }

    private void ScreenCanvas_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = HasAppDragData(e)
            ? System.Windows.DragDropEffects.Move
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void ScreenCanvas_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (HasAppDragData(e))
        {
            e.Effects = System.Windows.DragDropEffects.Move;
            e.Handled = true;
        }
    }

    private void SetSlotDropHighlight(Border card, bool isHighlighted)
    {
        if (isHighlighted)
        {
            card.BorderBrush = (Brush)Resources["AccentBrush"];
            card.BorderThickness = new Thickness(2);
            card.Background = (Brush)Resources["WindowSlotSelectedBrush"];
            return;
        }

        var isSelected = ReferenceEquals(card.Tag, _selectedSlot);
        card.BorderBrush = (Brush)Resources[isSelected ? "AccentBrush" : "BorderBrush"];
        card.BorderThickness = new Thickness(isSelected ? 2 : 1);
        card.Background = (Brush)Resources[isSelected ? "WindowSlotSelectedBrush" : "WindowSlotBrush"];
    }

    private static void SwapAppAssignments(WindowSlot first, WindowSlot second)
    {
        (first.ApplicationName, second.ApplicationName) = (second.ApplicationName, first.ApplicationName);
        (first.ApplicationId, second.ApplicationId) = (second.ApplicationId, first.ApplicationId);
        (first.AppUserModelId, second.AppUserModelId) = (second.AppUserModelId, first.AppUserModelId);
        (first.ExecutablePath, second.ExecutablePath) = (second.ExecutablePath, first.ExecutablePath);
        (first.ProcessName, second.ProcessName) = (second.ProcessName, first.ProcessName);
        (first.WindowTitle, second.WindowTitle) = (second.WindowTitle, first.WindowTitle);
    }

    private void SelectSlot(WindowSlot slot, Border? selectedCard = null)
    {
        _selectedSlot = slot;
        foreach (var card in ScreenCanvas.Children.OfType<Border>())
        {
            var isSelected = ReferenceEquals(card, selectedCard) || ReferenceEquals(card.Tag, slot);
            card.BorderBrush = isSelected
                ? (Brush)Resources["AccentBrush"]
                : (Brush)Resources["BorderBrush"];
            card.Background = (Brush)Resources[isSelected ? "WindowSlotSelectedBrush" : "WindowSlotBrush"];
            card.BorderThickness = new Thickness(isSelected ? 2 : 1);
            if (card.Child is Grid cardGrid &&
                cardGrid.Children.OfType<Border>().FirstOrDefault(child => Equals(child.Tag, "RegionBadge")) is { } badge)
            {
                badge.Background = (Brush)Resources[isSelected ? "AccentBrush" : "PreviewSurfaceBrush"];
                if (badge.Child is TextBlock badgeText)
                    badgeText.Foreground = (Brush)Resources[isSelected ? "AccentTextBrush" : "SlotTitleBrush"];
            }
        }
        UpdateFloatingCardZOrder();
        RemoveWindowButton.IsEnabled = true;
        UpdateSelectionPanel();
    }

    private void LayoutPreviewFrame_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var element = e.OriginalSource as DependencyObject;
        while (element is not null)
        {
            if (element is Border { Tag: WindowSlot } || element is Thumb)
                return;
            element = VisualTreeHelper.GetParent(element);
        }

        if (_selectedSlot is null)
            return;

        _selectedSlot = null;
        UpdateFloatingCardZOrder();
        foreach (var card in ScreenCanvas.Children.OfType<Border>().Where(card => card.Tag is WindowSlot))
        {
            card.BorderBrush = (Brush)Resources["BorderBrush"];
            card.Background = (Brush)Resources["WindowSlotBrush"];
            card.BorderThickness = new Thickness(1);
            if (card.Child is Grid cardGrid &&
                cardGrid.Children.OfType<Border>().FirstOrDefault(child => Equals(child.Tag, "RegionBadge")) is { } badge)
            {
                badge.Background = (Brush)Resources["PreviewSurfaceBrush"];
                if (badge.Child is TextBlock badgeText)
                    badgeText.Foreground = (Brush)Resources["SlotTitleBrush"];
            }
        }

        RemoveWindowButton.IsEnabled = false;
        UpdateSelectionPanel();
        UpdateStatusBar();
    }

    private void UpdateFloatingCardZOrder()
    {
        foreach (var card in ScreenCanvas.Children.OfType<Border>())
        {
            if (card.Tag is not WindowSlot { IsFloating: true } slot)
                continue;

            Panel.SetZIndex(card, ReferenceEquals(slot, _selectedSlot)
                ? 1000
                : 100 + (5 - Math.Clamp(slot.Layer, 1, 4)));
        }
    }

    private void RegionPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingRegionPicker && RegionPicker.SelectedItem is RegionChoice choice)
            SelectSlot(choice.Slot);
    }

    private void FloatingLayerPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingLayerPicker || _selectedSlot is not { IsFloating: true } slot ||
            FloatingLayerPicker.SelectedItem is not System.Windows.Controls.ComboBoxItem item ||
            !int.TryParse(item.Tag?.ToString(), out var layer))
            return;

        slot.Layer = layer;
        DrawLayout();
        SetStatus($"Floating window moved to Layer {layer}. Save the profile to keep the change.");
    }

    private void BringToFrontButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedSlot is not { IsFloating: true } slot)
            return;

        slot.Layer = 1;
        DrawLayout();
        SetStatus("Floating window brought to the front. Save the profile to keep the change.");
    }

    private void UpdateSelectionPanel(bool refreshAppPicker = true)
    {
        if (SelectionEditor is null)
            return;

        var hasSelectedSlot = _currentProfile is not null && _selectedSlot is not null &&
                              _currentProfile.Windows.Contains(_selectedSlot);
        SelectionEditor.Visibility = hasSelectedSlot ? Visibility.Visible : Visibility.Collapsed;
        SelectionHintText.Visibility = hasSelectedSlot ? Visibility.Collapsed : Visibility.Visible;
        RemoveWindowButton.IsEnabled = hasSelectedSlot;
        SelectedAppPicker.IsEnabled = !_loadingApps && _installedApps.Count > 0;
        if (!hasSelectedSlot)
        {
            _updatingRegionPicker = true;
            RegionPicker.ItemsSource = null;
            _updatingRegionPicker = false;
            SelectedAppPicker.ItemsSource = null;
            FloatingLayerPanel.Visibility = Visibility.Collapsed;
            BringToFrontButton.IsEnabled = false;
            FloatingInstructionsText.Visibility = Visibility.Collapsed;
            SetBoundsInputs(false, null);
            return;
        }

        var slot = _selectedSlot!;
        var isFloating = slot.IsFloating;
        _updatingRegionPicker = true;
        var regionChoices = new List<RegionChoice>();
        var tileNumber = 0;
        foreach (var window in _currentProfile!.Windows)
        {
            var label = window.IsFloating
                ? "Floating window"
                : $"Window {++tileNumber}";
            regionChoices.Add(new RegionChoice(window, label));
        }
        RegionPicker.ItemsSource = regionChoices;
        RegionPicker.SelectedItem = regionChoices.FirstOrDefault(choice => ReferenceEquals(choice.Slot, slot));
        _updatingRegionPicker = false;
        _updatingLayerPicker = true;
        FloatingLayerPicker.SelectedIndex = isFloating ? Math.Clamp(slot.Layer, 1, 4) - 1 : -1;
        _updatingLayerPicker = false;
        FloatingLayerPanel.Visibility = isFloating ? Visibility.Visible : Visibility.Collapsed;
        BringToFrontButton.IsEnabled = isFloating;
        FloatingInstructionsText.Visibility = isFloating ? Visibility.Visible : Visibility.Collapsed;
        WindowDetailsText.Text = isFloating
            ? "Position and size are percentages of the display work area."
            : "Drag a shared edge to resize tiled regions.";
        SetBoundsInputs(isFloating, slot);

        if (!refreshAppPicker)
            return;

        var appChoices = _installedApps.ToList();
        var savedChoice = FindSavedAppChoice(slot, appChoices);
        if (savedChoice is null &&
            (!string.IsNullOrWhiteSpace(slot.ApplicationName) || !string.IsNullOrWhiteSpace(slot.ProcessName)))
        {
            savedChoice = new AppChoice(
                string.IsNullOrWhiteSpace(slot.ApplicationName) ? slot.ProcessName : slot.ApplicationName,
                slot.ProcessName,
                slot.ExecutablePath,
                slot.AppUserModelId,
                slot.ApplicationId);
            appChoices.Add(savedChoice);
        }

        var wasUpdatingControls = _updatingControls;
        _updatingControls = true;
        SelectedAppPicker.ItemsSource = appChoices;
        SelectedAppPicker.ItemTemplate = (DataTemplate)Resources["AppChoiceTemplate"];
        SelectedAppPicker.SelectedItem = savedChoice;
        _updatingControls = wasUpdatingControls;
    }

    private void SetBoundsInputs(bool enabled, WindowSlot? slot)
    {
        var values = slot is null
            ? new[] { "", "", "", "" }
            : new[]
            {
                (slot.Left * 100).ToString("0.#", CultureInfo.CurrentCulture),
                (slot.Top * 100).ToString("0.#", CultureInfo.CurrentCulture),
                (slot.Width * 100).ToString("0.#", CultureInfo.CurrentCulture),
                (slot.Height * 100).ToString("0.#", CultureInfo.CurrentCulture)
            };
        var inputs = new[] { LeftInput, TopInput, WidthInput, HeightInput };
        for (var index = 0; index < inputs.Length; index++)
        {
            inputs[index].Text = values[index];
            inputs[index].IsEnabled = enabled;
        }
    }

    private void BoundsInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitBoundsInputs();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            UpdateSelectionPanel(refreshAppPicker: false);
            e.Handled = true;
        }
    }

    private void BoundsInput_LostFocus(object sender, RoutedEventArgs e)
    {
        CommitBoundsInputs();
    }

    private void CommitBoundsInputs()
    {
        if (_updatingControls || _selectedSlot is not WindowSlot slot || !slot.IsFloating)
            return;

        var inputs = new[] { LeftInput, TopInput, WidthInput, HeightInput };
        if (inputs.Any(input => !double.TryParse(input.Text, NumberStyles.Float,
                CultureInfo.CurrentCulture, out _)) ||
            !double.TryParse(LeftInput.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var left) ||
            !double.TryParse(TopInput.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var top) ||
            !double.TryParse(WidthInput.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var width) ||
            !double.TryParse(HeightInput.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var height) ||
            left < 0 || top < 0 || width < 12 || height < 12 ||
            left + width > 100 || top + height > 100)
        {
            UpdateSelectionPanel(refreshAppPicker: false);
            SetStatus("Enter valid percentages; position and size must fit within the display.");
            return;
        }

        slot.Left = left / 100;
        slot.Top = top / 100;
        slot.Width = width / 100;
        slot.Height = height / 100;
        DrawLayout();
        SetStatus("Floating window bounds updated.");
    }

    private void SelectedAppPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingControls || _selectedSlot is null || SelectedAppPicker.SelectedItem is not AppChoice choice)
            return;

        _selectedSlot.ApplicationName = choice.DisplayName;
        _selectedSlot.ApplicationId = choice.ApplicationId;
        _selectedSlot.AppUserModelId = choice.AppUserModelId;
        _selectedSlot.ExecutablePath = choice.ExecutablePath;
        _selectedSlot.ProcessName = choice.ProcessName;
        _selectedSlot.WindowTitle = "";
        var slotName = _selectedSlot.IsFloating
            ? "the floating window"
            : $"window {_currentProfile!.Windows.Where(window => !window.IsFloating).ToList().IndexOf(_selectedSlot) + 1}";
        DrawLayout();
        SetStatus($"Assigned {choice.DisplayName} to {slotName}. Save the profile to keep it.");
    }

    private string GetWindowDisplayName(WindowSlot slot)
    {
        if (!string.IsNullOrWhiteSpace(slot.ApplicationName))
            return slot.ApplicationName;

        if (string.IsNullOrWhiteSpace(slot.ProcessName))
            return "Choose an open window";

        return FindSavedAppChoice(slot, _installedApps)?.DisplayName ?? slot.ProcessName;
    }

    private static AppChoice? FindSavedAppChoice(WindowSlot slot, IReadOnlyList<AppChoice> choices)
    {
        return choices.FirstOrDefault(choice =>
                   !string.IsNullOrWhiteSpace(slot.ApplicationId) &&
                   string.Equals(choice.ApplicationId, slot.ApplicationId, StringComparison.OrdinalIgnoreCase))
               ?? choices.FirstOrDefault(choice =>
                   !string.IsNullOrWhiteSpace(slot.AppUserModelId) &&
                   string.Equals(choice.AppUserModelId, slot.AppUserModelId, StringComparison.OrdinalIgnoreCase))
               ?? choices.FirstOrDefault(choice =>
                   !string.IsNullOrWhiteSpace(slot.ExecutablePath) &&
                   string.Equals(choice.ExecutablePath, slot.ExecutablePath, StringComparison.OrdinalIgnoreCase))
               ?? choices.FirstOrDefault(choice =>
                   !string.IsNullOrWhiteSpace(slot.ProcessName) &&
                   string.Equals(choice.ProcessName, slot.ProcessName, StringComparison.OrdinalIgnoreCase));
    }

    private static string FormatBounds(NormalizedRect bounds)
    {
        return $"Left {bounds.Left:P0} · Top {bounds.Top:P0} · {bounds.Width:P0} × {bounds.Height:P0}";
    }

    private static NormalizedRect GetTiledBounds(int index, int count, string side, string fourSplitPreset)
    {
        if (count <= 1)
            return new NormalizedRect(0, 0, 1, 1);
        if (count == 2)
            return index == 0
                ? new NormalizedRect(0, 0, 0.5, 1)
                : new NormalizedRect(0.5, 0, 0.5, 1);

        if (count == 3)
        {
            return side switch
            {
                "Columns" => new NormalizedRect(index / 3d, 0, 1d / 3, 1),
                "Left" => index switch
                {
                    0 => new NormalizedRect(0, 0, 0.5, 0.5),
                    1 => new NormalizedRect(0, 0.5, 0.5, 0.5),
                    _ => new NormalizedRect(0.5, 0, 0.5, 1)
                },
                "Top" => index switch
                {
                    0 => new NormalizedRect(0, 0, 0.5, 0.5),
                    1 => new NormalizedRect(0.5, 0, 0.5, 0.5),
                    _ => new NormalizedRect(0, 0.5, 1, 0.5)
                },
                "Bottom" => index switch
                {
                    0 => new NormalizedRect(0, 0, 1, 0.5),
                    1 => new NormalizedRect(0, 0.5, 0.5, 0.5),
                    _ => new NormalizedRect(0.5, 0.5, 0.5, 0.5)
                },
                _ => index switch
                {
                    0 => new NormalizedRect(0, 0, 0.5, 1),
                    1 => new NormalizedRect(0.5, 0, 0.5, 0.5),
                    _ => new NormalizedRect(0.5, 0.5, 0.5, 0.5)
                }
            };
        }

        if (count == 4)
        {
            return fourSplitPreset switch
            {
                "CenterStack" => index switch
                {
                    0 => new NormalizedRect(0, 0, 1d / 3, 1),
                    1 => new NormalizedRect(1d / 3, 0, 1d / 3, 0.5),
                    2 => new NormalizedRect(1d / 3, 0.5, 1d / 3, 0.5),
                    _ => new NormalizedRect(2d / 3, 0, 1d / 3, 1)
                },
                "LeftStack" => index switch
                {
                    0 => new NormalizedRect(0, 0, 1d / 3, 0.5),
                    1 => new NormalizedRect(0, 0.5, 1d / 3, 0.5),
                    2 => new NormalizedRect(1d / 3, 0, 1d / 3, 1),
                    _ => new NormalizedRect(2d / 3, 0, 1d / 3, 1)
                },
                "RightStack" => index switch
                {
                    0 => new NormalizedRect(0, 0, 1d / 3, 1),
                    1 => new NormalizedRect(1d / 3, 0, 1d / 3, 1),
                    2 => new NormalizedRect(2d / 3, 0, 1d / 3, 0.5),
                    _ => new NormalizedRect(2d / 3, 0.5, 1d / 3, 0.5)
                },
                _ => index switch
                {
                    0 => new NormalizedRect(0, 0, 0.5, 0.5),
                    1 => new NormalizedRect(0.5, 0, 0.5, 0.5),
                    2 => new NormalizedRect(0, 0.5, 0.5, 0.5),
                    _ => new NormalizedRect(0.5, 0.5, 0.5, 0.5)
                }
            };
        }

        return index switch
        {
            0 => new NormalizedRect(0, 0, 0.5, 0.5),
            1 => new NormalizedRect(0.5, 0, 0.5, 0.5),
            2 => new NormalizedRect(0, 0.5, 0.5, 0.5),
            _ => new NormalizedRect(0.5, 0.5, 0.5, 0.5)
        };
    }

    private static NormalizedRect GetSlotBounds(LayoutProfile profile, WindowSlot slot)
    {
        return new NormalizedRect(slot.Left, slot.Top, slot.Width, slot.Height);
    }

    private static void NormalizeTiledLayout(LayoutProfile profile)
    {
        var tiles = profile.Windows.Where(window => !window.IsFloating).ToList();
        if (tiles.Count == 0 || IsValidTiledLayout(tiles))
            return;

        InitializeTiledLayout(profile);
    }

    private static bool IsValidTiledLayout(IReadOnlyList<WindowSlot> tiles)
    {
        var rectangles = tiles.Select(slot => new NormalizedRect(slot.Left, slot.Top, slot.Width, slot.Height)).ToList();
        foreach (var rect in rectangles)
        {
            if (!double.IsFinite(rect.Left) || !double.IsFinite(rect.Top) ||
                !double.IsFinite(rect.Width) || !double.IsFinite(rect.Height) ||
                rect.Left < 0 || rect.Top < 0 || rect.Width <= 0 || rect.Height <= 0 ||
                rect.Left + rect.Width > 1.00001 || rect.Top + rect.Height > 1.00001)
                return false;
        }

        if (rectangles.Count == 1)
            return true;

        for (var first = 0; first < rectangles.Count; first++)
        {
            for (var second = first + 1; second < rectangles.Count; second++)
            {
                var horizontalOverlap = Math.Min(
                    rectangles[first].Left + rectangles[first].Width,
                    rectangles[second].Left + rectangles[second].Width) -
                    Math.Max(rectangles[first].Left, rectangles[second].Left);
                var verticalOverlap = Math.Min(
                    rectangles[first].Top + rectangles[first].Height,
                    rectangles[second].Top + rectangles[second].Height) -
                    Math.Max(rectangles[first].Top, rectangles[second].Top);
                if (horizontalOverlap > 0.00001 && verticalOverlap > 0.00001)
                    return false;
            }
        }

        var totalArea = rectangles.Sum(rect => rect.Width * rect.Height);
        return Math.Abs(totalArea - 1) <= 0.0001;
    }

    private static void InitializeTiledLayout(LayoutProfile profile)
    {
        var tiles = profile.Windows.Where(window => !window.IsFloating).ToList();
        for (var index = 0; index < tiles.Count; index++)
        {
            var bounds = GetTiledBounds(index, tiles.Count, profile.ThreeSplitSide, profile.FourSplitPreset);
            tiles[index].Left = bounds.Left;
            tiles[index].Top = bounds.Top;
            tiles[index].Width = bounds.Width;
            tiles[index].Height = bounds.Height;
        }
    }

    private static string SerializeProfile(LayoutProfile profile) => JsonSerializer.Serialize(profile);

    private bool HasUnsavedChanges()
    {
        return _currentProfile is not null &&
               (_unsavedNewProfiles.Contains(_currentProfile) ||
                !string.Equals(SerializeProfile(_currentProfile), _savedProfileSnapshot, StringComparison.Ordinal) ||
                !string.Equals(ProfileNameBox.Text.Trim(), _currentProfile.Name, StringComparison.Ordinal));
    }

    private void UpdateStatusBar()
    {
        if (StatusText is null)
            return;

        var parts = new List<string>();
        if (_currentProfile is not null)
            parts.Add($"{_currentProfile.Windows.Count} windows");
        parts.Add(_loadingApps ? "Refreshing apps..." : $"{_installedApps.Count} apps");
        parts.Add(HasUnsavedChanges() ? "Unsaved changes" : "Saved");
        if (!string.IsNullOrWhiteSpace(_statusMessage) && _statusMessage != "Ready")
            parts.Add(_statusMessage);
        else if (parts.Count == 0)
            parts.Add("Ready");

        StatusText.Text = string.Join("  ·  ", parts);
    }

    private void SetStatus(string message)
    {
        _statusMessage = message;
        UpdateStatusBar();
    }

    private enum ResizeCorner
    {
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight
    }

    private sealed record RegionChoice(WindowSlot Slot, string Label)
    {
        public override string ToString() => Label;
    }
}

public sealed class ProfileStore
{
    public List<LayoutProfile> Profiles { get; set; } = [];
}

public sealed class AppearanceSettings
{
    public string Theme { get; set; } = "System";
}

public sealed class LayoutProfile
{
    public string Name { get; set; } = "New profile";
    public string ThreeSplitSide { get; set; } = "Right";
    public string FourSplitPreset { get; set; } = "Grid";
    public string? DisplayDeviceName { get; set; }
    public ObservableCollection<WindowSlot> Windows { get; set; } = [];
}

public sealed class WindowSlot
{
    public string ApplicationName { get; set; } = "";
    public string ApplicationId { get; set; } = "";
    public string AppUserModelId { get; set; } = "";
    public string ExecutablePath { get; set; } = "";
    public string ProcessName { get; set; } = "";
    public string WindowTitle { get; set; } = "";
    public bool IsFloating { get; set; }
    public int Layer { get; set; } = 1;
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; } = 1;
    public double Height { get; set; } = 1;

    public WindowSlot Copy() => new()
    {
        ApplicationName = ApplicationName,
        ApplicationId = ApplicationId,
        AppUserModelId = AppUserModelId,
        ExecutablePath = ExecutablePath,
        ProcessName = ProcessName,
        WindowTitle = WindowTitle,
        IsFloating = IsFloating,
        Layer = Layer,
        Left = Left,
        Top = Top,
        Width = Width,
        Height = Height
    };
}

public sealed record AppChoice(
    string DisplayName,
    string ProcessName,
    string ExecutablePath,
    string AppUserModelId,
    string ApplicationId)
{
    public ImageSource? IconSource => AppIconCache.Get(ExecutablePath, ApplicationId, AppUserModelId);

    public override string ToString() => DisplayName;
}

internal static class AppIconCache
{
    private static readonly Guid ShellItemImageFactoryId = new("BCC18B79-BA16-442F-80C4-8A59C30C463B");
    private static readonly Dictionary<string, ImageSource?> Icons = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Get(string executablePath, string applicationId, string appUserModelId)
    {
        var shellAppId = !string.IsNullOrWhiteSpace(appUserModelId) ? appUserModelId : applicationId;
        var key = File.Exists(executablePath)
            ? $"file:{executablePath}"
            : !string.IsNullOrWhiteSpace(shellAppId) ? $"app:{shellAppId}" : "";
        if (key.Length == 0)
            return null;
        if (Icons.TryGetValue(key, out var cached))
            return cached;

        var source = File.Exists(executablePath) ? GetExecutableIcon(executablePath) : null;
        source ??= GetShellAppIcon(shellAppId);
        return Icons[key] = source;
    }

    private static ImageSource? GetExecutableIcon(string executablePath)
    {
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(executablePath);
            if (icon is null)
                return null;

            var source = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(32, 32));
            source.Freeze();
            return source;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or ExternalException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static ImageSource? GetShellAppIcon(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
            return null;

        var parsingName = appId.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
            ? appId
            : $@"shell:AppsFolder\{appId}";
        IntPtr itemIdList = IntPtr.Zero;
        IntPtr bitmap = IntPtr.Zero;
        IShellItemImageFactory? imageFactory = null;
        try
        {
            var interfaceId = ShellItemImageFactoryId;
            if (SHParseDisplayName(parsingName, IntPtr.Zero, out itemIdList, 0, out _) != 0 ||
                SHCreateItemFromIDList(itemIdList, ref interfaceId, out imageFactory) != 0 ||
                imageFactory.GetImage(new NativeSize(32, 32), 0x5, out bitmap) != 0 ||
                bitmap == IntPtr.Zero)
                return null;

            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(32, 32));
            source.Freeze();
            return source;
        }
        catch (Exception exception) when (exception is COMException or ExternalException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
        finally
        {
            if (bitmap != IntPtr.Zero)
                DeleteObject(bitmap);
            if (imageFactory is not null)
                Marshal.ReleaseComObject(imageFactory);
            if (itemIdList != IntPtr.Zero)
                CoTaskMemFree(itemIdList);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativeSize(int width, int height)
    {
        public readonly int Width = width;
        public readonly int Height = height;
    }

    [ComImport]
    [Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeSize size, uint flags, out IntPtr bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(
        string name,
        IntPtr bindContext,
        out IntPtr itemIdList,
        uint attributesIn,
        out uint attributesOut);

    [DllImport("shell32.dll", PreserveSig = true)]
    private static extern int SHCreateItemFromIDList(
        IntPtr itemIdList,
        ref Guid interfaceId,
        out IShellItemImageFactory imageFactory);

    [DllImport("ole32.dll")]
    private static extern void CoTaskMemFree(IntPtr memory);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);
}

public sealed record DisplayChoice(string DeviceName, string DisplayName, int Width, int Height)
{
    public override string ToString() => DisplayName;
}
public readonly record struct NormalizedRect(double Left, double Top, double Width, double Height);
internal readonly record struct TileEdge(
    WindowSlot Before,
    WindowSlot After,
    double Coordinate,
    double Start,
    double End);
