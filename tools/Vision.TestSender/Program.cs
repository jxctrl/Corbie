using System.Net.Sockets;

using Vision.Protocol;
using Vision.Protocol.Frames;

if (args.Length < 2)
{
    Console.WriteLine("Usage: Vision.TestSender <ip-address> <file.jpg | folder-of-jpg-frames> [--fps 30]");
    Console.WriteLine("  file    - the same picture is sent over and over");
    Console.WriteLine("  folder  - its .jpg files are sent in name order, one per frame, then the last one is held");
    return;
}

double fps = 30;
for (int i = 2; i + 1 < args.Length; i++)
    if (args[i] == "--fps") fps = double.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture);

var frames = Directory.Exists(args[1])
    ? Directory.EnumerateFiles(args[1], "*.jpg").Order(StringComparer.OrdinalIgnoreCase).ToList()
    : [args[1]];
if (frames.Count == 0)
{
    Console.WriteLine("No .jpg frames found.");
    return;
}

using var client = new TcpClient();
await client.ConnectAsync(args[0], Ports.Frames);
await using var stream = client.GetStream();

Console.WriteLine($"Sending {frames.Count} frame(s) at {fps:F0} fps (Ctrl+C stops)...");
var clock = System.Diagnostics.Stopwatch.StartNew();
uint number = 0;
byte[] jpeg = [];
while (true)
{
    // A single file is repeated forever; a folder plays once and then holds its last frame.
    int index = Math.Min((int)number, frames.Count - 1);
    if (number == 0 || index < frames.Count - 1 || jpeg.Length == 0)
        jpeg = await File.ReadAllBytesAsync(frames[index]);

    await FrameWriter.WriteFrameAsync(stream, number++, jpeg);

    var next = TimeSpan.FromSeconds(number / fps);
    var wait = next - clock.Elapsed;
    if (wait > TimeSpan.Zero) await Task.Delay(wait);
}
