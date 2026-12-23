using System;
using System.Collections.ObjectModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Input;

using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Win32;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

using Windows.System;
using Windows.UI.ViewManagement;

namespace AutoWiFiSwitcher;

public sealed partial class MainWindow : Window
{
	private const string ReleasesUrl = "https://github.com/inoyakaigor/auto-wifi-switcher/releases/latest";
	private static readonly TimeSpan ForceScanInterval = TimeSpan.FromSeconds(60);

	private readonly Settings _settings;
	private readonly WifiWatcher _watcher;
	// Kept alive: without a reference the event stops firing once GC collects the object.
	private readonly UISettings _uiSettings = new();
	private Timer? _forceScanTimer;
	private Icon? _trayIcon;
	private bool _shownOnce;

	internal ObservableCollection<NetworkItem> Networks { get; } = [];

	public ICommand ShowWindowCommand { get; }
	public ICommand CheckForUpdatesCommand { get; }
	public ICommand CloseCommand { get; }

	public string AppVersion => $"Version {Assembly.GetExecutingAssembly().GetName().Version}";

	public MainWindow()
	{
		ShowWindowCommand = Command(ShowWindow);
		CheckForUpdatesCommand = Command(() => _ = Launcher.LaunchUriAsync(new Uri(ReleasesUrl)));
		CloseCommand = Command(() => Application.Current.Exit());

		_settings = Settings.Load() ?? FirstRunSettings();
		Log.Enabled = _settings.WriteLog;
		_watcher = new WifiWatcher(() => _settings);

		InitializeComponent();
		// x:Bind normally initializes when the window first loads. This window starts hidden,
		// so without this the tray click and menu commands stay null until it is shown.
		Bindings.Update();

		AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
		// The cross hides the window: the app lives in the tray.
		AppWindow.Closing += (_, e) =>
		{
			e.Cancel = true;
			AppWindow.Hide();
		};

		foreach (var ssid in _settings.Priority)
			Networks.Add(new NetworkItem(ssid));
		ForceScanCheckBox.IsChecked = _settings.ForceScan;
		NoSuggestCheckBox.IsChecked = !_settings.SuggestUnknown;
		NoNotifyCheckBox.IsChecked = !_settings.NotifySwitch;
		WriteLogCheckBox.IsChecked = _settings.WriteLog;
		ApplyForceScan();

		// The window is never activated at start, so the tray icon has to be created by hand.
		TrayIcon.ForceCreate(enablesEfficiencyMode: false);
		UpdateTrayIcon();
		_uiSettings.ColorValuesChanged += (_, _) => DispatcherQueue.TryEnqueue(UpdateTrayIcon);

		_watcher.StateChanged += () => DispatcherQueue.TryEnqueue(RefreshState);
		_watcher.Switched += ssid =>
		{
			if (_settings.NotifySwitch)
				Notify(new AppNotificationBuilder().AddText($"Switched to {ssid}"));
		};
		_watcher.UnknownNetwork += ssid => Notify(new AppNotificationBuilder()
			.AddText($"{ssid} is not in your list")
			.AddText("Add it to let Auto Wi-Fi Switcher manage it.")
			.AddButton(new AppNotificationButton("Add").AddArgument("action", "add").AddArgument("ssid", ssid))
			.AddButton(new AppNotificationButton("Ignore").AddArgument("action", "ignore").AddArgument("ssid", ssid)));
		_ = _watcher.StartAsync();

		Closed += (_, _) =>
		{
			_forceScanTimer?.Dispose();
			TrayIcon.Dispose();
			_trayIcon?.Dispose();
		};
	}

	public void ShowWindow()
	{
		AppWindow.Show();
		if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } minimized)
			minimized.Restore();
		Activate();
		// Activate() alone leaves the window behind the active window of another app.
		var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
		SetForegroundWindow(hwnd);

		// A window that was never shown comes up maximized. Restore() only works once the
		// window is visible, so un-maximize after Show, then set a normal size, centered.
		if (!_shownOnce)
		{
			_shownOnce = true;
			if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized } presenter)
				presenter.Restore();
			var scale = GetDpiForWindow(hwnd) / 96.0;
			var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
			int w = (int)(560 * scale), h = (int)(680 * scale);
			AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
		}
		_ = _watcher.ScanAsync();
	}

	/// <summary>Called by App for the buttons of the "not in your list" notification.</summary>
	public void HandleNotification(string action, string ssid)
	{
		if (action == "add" && !_settings.Priority.Contains(ssid))
		{
			Networks.Add(new NetworkItem(ssid));
			SavePriority();
			_ = _watcher.ScanAsync();
		}
		else if (action == "ignore" && !_settings.Ignored.Contains(ssid))
		{
			_settings.Ignored = _settings.Ignored.Append(ssid).ToList();
			_settings.Save();
		}
	}

	private static Settings FirstRunSettings()
	{
		var settings = new Settings { Priority = WlanProfiles.Get() };
		settings.Save();
		return settings;
	}

	private void RefreshState()
	{
		foreach (var item in Networks)
			item.Update(_watcher.Visible.TryGetValue(item.Ssid, out var bars) ? bars : null, item.Ssid == _watcher.ConnectedSsid);
		LocationInfoBar.IsOpen = _watcher.LocationDenied;
		UpdateTrayIcon();
	}

	private void UpdateTrayIcon()
	{
		// The tray follows the Windows (taskbar) theme, not the app theme.
		var light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1;
		var name = (light ? "tray-light" : "tray-dark") + (_watcher.LocationDenied ? "-warn" : "") + ".ico";

		// Pick the frame drawn for the current DPI instead of scaling the 16 px one.
		var size = GetSystemMetricsForDpi(SM_CXSMICON, GetDpiForSystem());
		var old = _trayIcon;
		_trayIcon = new Icon(Path.Combine(AppContext.BaseDirectory, "Assets", name), size, size);
		TrayIcon.Icon = _trayIcon;
		old?.Dispose();
	}

	private void SavePriority()
	{
		_settings.Priority = Networks.Select(n => n.Ssid).ToList();
		_settings.Save();
		RefreshState();
	}

	private void NetworksReordered(ListViewBase sender, DragItemsCompletedEventArgs args)
	{
		SavePriority();
		_ = _watcher.ScanAsync();
	}

	private void RemoveNetwork(object sender, RoutedEventArgs e)
	{
		if ((sender as FrameworkElement)?.Tag is not NetworkItem item)
			return;
		Networks.Remove(item);
		_watcher.ForgetSuggestion(item.Ssid);
		SavePriority();
	}

	private void ImportFromWindows(object sender, RoutedEventArgs e)
	{
		foreach (var ssid in WlanProfiles.Get().Where(s => !_settings.Priority.Contains(s)))
			Networks.Add(new NetworkItem(ssid));
		SavePriority();
		_ = _watcher.ScanAsync();
	}

	private void OpenLocationSettings(object sender, RoutedEventArgs e) =>
		_ = Launcher.LaunchUriAsync(new Uri("ms-settings:privacy-location"));

	private void ForceScanChanged(object sender, RoutedEventArgs e)
	{
		_settings.ForceScan = ForceScanCheckBox.IsChecked == true;
		_settings.Save();
		ApplyForceScan();
	}

	private void NoSuggestChanged(object sender, RoutedEventArgs e)
	{
		_settings.SuggestUnknown = NoSuggestCheckBox.IsChecked != true;
		_settings.Save();
	}

	private void NoNotifyChanged(object sender, RoutedEventArgs e)
	{
		_settings.NotifySwitch = NoNotifyCheckBox.IsChecked != true;
		_settings.Save();
	}

	private void WriteLogChanged(object sender, RoutedEventArgs e)
	{
		_settings.WriteLog = Log.Enabled = WriteLogCheckBox.IsChecked == true;
		_settings.Save();
	}

	private void ApplyForceScan()
	{
		_forceScanTimer?.Dispose();
		_forceScanTimer = _settings.ForceScan
			? new Timer(_ => ScanOnTimer(), null, ForceScanInterval, ForceScanInterval)
			: null;
	}

	private void ScanOnTimer()
	{
		if (_watcher.CouldSwitchToBetter)
			_ = _watcher.ScanAsync();
	}

	private static void Notify(AppNotificationBuilder builder) =>
		AppNotificationManager.Default.Show(builder.BuildNotification());

	private static StandardUICommand Command(Action action)
	{
		var command = new StandardUICommand();
		command.ExecuteRequested += (_, _) => action();
		return command;
	}

	private const int SM_CXSMICON = 49;

	[DllImport("user32.dll")]
	private static extern int GetSystemMetricsForDpi(int index, uint dpi);

	[DllImport("user32.dll")]
	private static extern uint GetDpiForSystem();

	[DllImport("user32.dll")]
	private static extern uint GetDpiForWindow(IntPtr hwnd);

	[DllImport("user32.dll")]
	private static extern bool SetForegroundWindow(IntPtr hwnd);
}
