namespace Gp2040CommandSender;

public static class SenderLoop
{
    public static int Run(string id, Action<IReadOnlyDictionary<short,int>> show, Action? renew = null)
    {
        Console.WriteLine($"READY sender={id}");
        var state = new TimedPanel();
        using var input = new StreamReader(Console.OpenStandardInput());
        var line = input.ReadLineAsync();
        long next = Environment.TickCount64 + 600;
        while (true)
        {
            string? command = null;
            if (line.Wait(10))
            {
                if (line.Result is null or "QUIT" or "EXIT") return 0;
                command = line.Result;
                line = input.ReadLineAsync();
            }
            long now = Environment.TickCount64;
            if (now >= next)
            {
                renew?.Invoke();
                next = now + 600;
            }
            if (state.Update(command, now)) show(state.Frame);
        }
    }
}

public sealed class TimedPanel
{
    private readonly Panel panel = new();
    private readonly Dictionary<short,(int Color,long End)> flashes = new();
    public Dictionary<short,int> Frame { get; } = new();

    public bool Update(string? command, long now)
    {
        if (command == null && !flashes.Values.Any(f => f.End <= now)) return false;
        bool dirty = false;
        foreach (var key in flashes.Where(f => f.Value.End <= now).Select(f => f.Key).ToArray())
        {
            flashes.Remove(key);
            Frame[key] = panel.Colors.GetValueOrDefault(key);
            dirty = true;
        }
        if (command != null)
        {
            var words = command.Trim().ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words is ["FLASH",var target,var color,var duration] &&
                int.TryParse(duration,out int ms) && ms is >0 and <=60000)
            {
                var temp = new Panel();
                if (temp.Apply(target+" "+color))
                {
                    foreach (var pair in temp.Colors) flashes[pair.Key] = (pair.Value,now+ms);
                    dirty = true;
                }
            }
            else
            {
                if (words is ["CLEAR"]) flashes.Clear();
                dirty |= panel.Apply(command);
            }
        }
        if (!dirty) return false;
        foreach (var pair in panel.Colors) Frame[pair.Key] = pair.Value;
        foreach (var pair in flashes) Frame[pair.Key] = pair.Value.Color;
        return true;
    }
}
