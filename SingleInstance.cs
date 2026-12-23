using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace AutoWiFiSwitcher;

/// <summary>
/// Lets only one copy run: two copies would both switch networks and both write settings.json.
/// A second launch (Start menu shortcut) signals the first one to show its window.
/// </summary>
internal static class SingleInstance
{
	// Also used as AppMutex-style id by the installer; must not change between builds.
	private const string SignalName = "AutoWiFiSwitcher.SingleInstance.3D6A9B1E-74C2-4F0B-A8E5-1C9D2F6B7A40"
#if DEBUG
		// A dev build runs next to the installed one instead of just poking its window.
		+ ".Debug"
#endif
		;

	// Keep the handle: if GC collects it the event disappears and the next launch thinks it is first.
	private static EventWaitHandle? _signal;

	/// <returns>false when another copy is running; it has been signaled and this process must exit.</returns>
	public static bool TryClaim(Action onSecondInstance)
	{
		_signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName, out bool createdNew);
		if (!createdNew)
		{
			// Windows lets only the process the user just started come to the front; pass that right on.
			AllowSetForegroundWindow(AnyProcess);
			_signal.Set();
			_signal.Dispose();
			_signal = null;
			return false;
		}

		new Thread(() =>
		{
			while (true)
			{
				_signal.WaitOne();
				onSecondInstance();
			}
		})
		{ IsBackground = true, Name = "SingleInstance listener" }.Start();
		return true;
	}

	private const int AnyProcess = -1;

	[DllImport("user32.dll")]
	private static extern bool AllowSetForegroundWindow(int processId);
}
