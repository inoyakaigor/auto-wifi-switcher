using System;
using System.IO;

namespace AutoWiFiSwitcher;

/// <summary>
/// Plain text log next to settings.json, written only when the "Write a log" setting is on.
/// </summary>
internal static class Log
{
	private const long MaxSize = 1024 * 1024;
	private static readonly string FilePath = Path.Combine(Settings.DataDirectory, "log.txt");
	private static readonly object Lock = new();

	public static bool Enabled { get; set; }

	public static void Write(string message)
	{
		if (!Enabled)
			return;
		try
		{
			lock (Lock)
			{
				Directory.CreateDirectory(Settings.DataDirectory);
				// Keep one previous file, so the log never grows past ~2 MB.
				if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxSize)
					File.Move(FilePath, Path.ChangeExtension(FilePath, ".old.txt"), overwrite: true);
				File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
			}
		}
		catch (IOException)
		{
			// A log line is not worth crashing the app.
		}
	}
}
