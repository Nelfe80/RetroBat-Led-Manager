using HidSharp;
using Gp2040CommandSender;

if (args is not ["scan"] && args is not ["daemon", "--sender", _, "--board", _])
{
    Console.Error.WriteLine("scan | daemon --sender P1 --board <16 hex digits>");
    return 2;
}
bool scan = args.Length == 1;
bool found = false;
foreach (var device in DeviceList.Local.GetHidDevices())
{
    try
    {
        if (device.GetMaxInputReportLength() != 65 || device.GetMaxOutputReportLength() != 65 ||
            !device.GetReportDescriptor().DeviceItems.Any(item => item.Usages.GetAllValues().Contains(0xff470001u)))
            continue;
        using var stream = device.Open();
        stream.ReadTimeout = stream.WriteTimeout = 400;
        using var session = new HlpSession(request =>
        {
            var report = new byte[65]; // leading zero HID report ID
            request.CopyTo(report,1);
            stream.Write(report);
            for (int i = 0; i < 16; ++i)
            {
                if (stream.Read(report,0,65) != 65 || report[0] != 0)
                    throw new IOException("Malformed HID report");
                if (report[1] == (request[0] | 128) && report[2] == request[1])
                    return report[1..];
            }
            throw new IOException("No matching HLP reply");
        });
        var id = session.Identify();
        if (scan) { Console.WriteLine($"GP2040-CE HLP 1.x {id}"); found = true; continue; }
        if (!id.Equals(args[4], StringComparison.OrdinalIgnoreCase)) continue;
        session.Claim();
        Console.WriteLine($"READY sender={args[2]}");
        var panel = new Panel();
        using var input = new StreamReader(Console.OpenStandardInput());
        var line = input.ReadLineAsync();
        long next = Environment.TickCount64 + 600;
        while (true)
        {
            if (Environment.TickCount64 >= next)
            {
                session.Claim();
                next = Environment.TickCount64 + 600;
            }
            if (!line.Wait(50)) continue;
            if (line.Result is null or "QUIT" or "EXIT") return 0;
            if (panel.Apply(line.Result)) session.Show(panel.Colors);
            line = input.ReadLineAsync();
        }
    }
    catch (Exception ex) { Console.Error.WriteLine($"HLP: {ex.Message}"); }
}
if (!found) Console.Error.WriteLine("No usable matching GP2040-CE. Check Host Lighting, USB mode and board ID.");
return found ? 0 : 1;
