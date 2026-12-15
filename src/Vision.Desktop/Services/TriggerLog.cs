using System.IO;

namespace Vision.Desktop.Services;

/// <summary>
/// Opt-in diagnostics for the teleport triggers (hand seal, hotkey): one CSV line per event in
/// <c>trigger-log.csv</c> inside the user-data folder, written only when the environment variable
/// <c>CORBIE_TRIGGER_LOG</c> is set. It records timings and detector states, never any image data, so a seal
/// can be checked against the real camera without keeping video of the person.
/// </summary>
internal static class TriggerLog
{
    private static readonly bool Enabled = Environment.GetEnvironmentVariable("CORBIE_TRIGGER_LOG") is { Length: > 0 };
    private static readonly Lock Gate = new();
    private static StreamWriter? _writer;

    public static void Write(string kind, string detail = "")
    {
        if (!Enabled) return;

        lock (Gate)
        {
            try
            {
                if (_writer is null)
                {
                    Directory.CreateDirectory(AppPaths.UserData);
                    _writer = new StreamWriter(Path.Combine(AppPaths.UserData, "trigger-log.csv"), append: true) { AutoFlush = true };
                    _writer.WriteLine("unix_ms,event,detail");
                }

                _writer.WriteLine($"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()},{kind},{detail}");
            }
            catch (IOException)
            {
                // Diagnostics must never take the app down.
            }
        }
    }
}
