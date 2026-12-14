using System;
using System.IO;
using System.Runtime.InteropServices;

using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;

namespace AutoWiFiSwitcher;

public partial class App : Application
{
	private MainWindow? _window;

	public App()
	{
		InitializeComponent();

		// The app sits in the tray for days; an unhandled exception in any event handler
		// would kill it silently. Log it and tell the user instead.
		UnhandledException += (_, e) =>
		{
			e.Handled = true;
			ReportCrash(e.Exception);
		};
	}

	protected override void OnLaunched(LaunchActivatedEventArgs args)
	{
		if (!SingleInstance.TryClaim(() => _window?.DispatcherQueue.TryEnqueue(() => _window.ShowWindow())))
		{
			Exit();
			return;
		}

		// Register before the window exists: a toast button click can be what started this process.
		AppNotificationManager.Default.NotificationInvoked += (_, e) => _window?.DispatcherQueue.TryEnqueue(() => HandleNotification(e.Arguments));
		AppNotificationManager.Default.Register("Auto Wi-Fi Switcher", new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "app.png")));

		// The window is created hidden: the app starts in the tray.
		_window = new MainWindow();

		if (AppInstance.GetCurrent().GetActivatedEventArgs().Data is AppNotificationActivatedEventArgs toast)
			HandleNotification(toast.Arguments);
	}

	private void HandleNotification(System.Collections.Generic.IDictionary<string, string> arguments)
	{
		if (arguments.TryGetValue("action", out var action) && arguments.TryGetValue("ssid", out var ssid))
			_window?.HandleNotification(action, ssid);
		else
			_window?.ShowWindow();
	}

	private static void ReportCrash(Exception exception)
	{
		var path = Path.Combine(Settings.DataDirectory, "crash.log");
		try
		{
			Directory.CreateDirectory(Settings.DataDirectory);
			File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {exception}\n\n");
		}
		catch (Exception)
		{
			// Nowhere left to report a failed report.
		}

		// 0x10 = MB_ICONERROR.
		MessageBox(IntPtr.Zero,
			$"Auto Wi-Fi Switcher hit an unexpected error.\n\n{exception.GetType().Name}: {exception.Message}\n\nDetails: {path}",
			"Auto Wi-Fi Switcher", 0x10);
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);
}
