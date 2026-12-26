using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using LedManager.Setup.Localization;
using LedManager.Setup.Serial;

namespace LedManager.Setup.Views;

public sealed class BoardsView : ScrollViewer
{
    public BoardsView(string? root)
    {
        var stack = new StackPanel { Margin = new Thickness(18) };
        Content = stack;
        stack.Children.Add(new TextBlock { Text = L.T("Cartes LED", "LED boards"), FontSize = 24 });
        var player = new ComboBox { ItemsSource = new[] {"P1","P2","P3","P4"}, SelectedIndex = 0 };
        var scan = new Button { Content = L.T("Détecter GP2040-CE", "Scan GP2040-CE") };
        var driver = new ComboBox { ItemsSource = new[] {"GP2040-CE","WLED · IPv4 / DDP","Ultimarc · PacLED64 / I-PAC Ultimate"}, SelectedIndex=0 };
        var address = new TextBox { Visibility = Visibility.Collapsed, ToolTip = "WLED IPv4" };
        var offset = new TextBox { Visibility = Visibility.Collapsed };
        var boards = new ComboBox();
        driver.SelectionChanged += (_,_) =>
        {
            boards.Items.Clear();
            bool wled = driver.SelectedIndex == 1;
            scan.Visibility = boards.Visibility = wled ? Visibility.Collapsed : Visibility.Visible;
            address.Visibility = wled ? Visibility.Visible : Visibility.Collapsed;
            offset.Visibility = driver.SelectedIndex == 0 ? Visibility.Collapsed : Visibility.Visible;
            offset.Text = wled ? "0" : "1";
            offset.ToolTip = wled ? "First LED (0-based)" : "First RGB channel (1-based)";
            scan.Content = driver.SelectedIndex == 2 ? "Scan Ultimarc" : "Scan GP2040-CE";
        };
        var apply = new Button { Content = L.T("Affecter au joueur", "Assign to player") };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = L.T(
            "Activer Host Lighting puis arrêter LedManager avant la détection. Le Pico reste disponible dans l’assistant.",
            "Enable Host Lighting and stop LedManager before scanning. Pico remains available in the wizard.") };
        foreach (var control in new FrameworkElement[]{player,driver,scan,boards,address,offset,apply,status})
        {
            control.Margin = new Thickness(0,8,0,4);
            stack.Children.Add(control);
        }
        if (root == null) { apply.IsEnabled = scan.IsEnabled = false; return; }
        var exe = Path.Combine(root,"Gp2040CommandSender.exe");
        scan.Click += async (_,_) =>
        {
            boards.Items.Clear();
            driver.IsEnabled = scan.IsEnabled = false;
            try
            {
                if (LedManagerProcess.IsRunning()) throw new IOException(L.T("Arrêtez LedManager.", "Stop LedManager first."));
                using var p = Process.Start(new ProcessStartInfo(exe,driver.SelectedIndex==2?"pac-scan":"scan") {
                    UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true
                })!;
                var output = p.StandardOutput.ReadToEndAsync();
                var errors = p.StandardError.ReadToEndAsync();
                using var timeout = new CancellationTokenSource(15000);
                try { await p.WaitForExitAsync(timeout.Token); }
                catch (OperationCanceledException) { if (!p.HasExited) p.Kill(); throw; }
                var found = new List<string>();
                foreach (var line in (await output).Split('\n',StringSplitOptions.TrimEntries))
                {
                    if (line.StartsWith("GP2040-CE HLP ") || line.StartsWith("PacLED64 ") || line.StartsWith("I-PAC-Ultimate ")) boards.Items.Add(line.Split(' ')[^1]);
                    else if (line.Length > 0) found.Add(line);
                }
                boards.SelectedIndex = boards.Items.Count > 0 ? 0 : -1;
                status.Text = string.Join("\n", found) + "\n" + await errors;
            }
            catch(Exception e) { status.Text = e.Message; }
            finally { driver.IsEnabled = scan.IsEnabled = true; }
        };
        apply.Click += (_,_) =>
        {
            try
            {
                string id = (string)player.SelectedItem;
                bool wled = driver.SelectedIndex == 1;
                var serial = wled ? address.Text.Trim() : boards.SelectedItem as string;
                if (serial == null || (wled ? !System.Net.IPAddress.TryParse(serial, out var ip) ||
                    ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || ip.ToString()!=serial ||
                    ip.GetAddressBytes()[0] >= 224 || ip.Equals(System.Net.IPAddress.Any)
                    : serial.Length != 16 || !serial.All(Uri.IsHexDigit)))
                    throw new IOException(L.T("Sélection ou IPv4 invalide", "Invalid board or IPv4"));
                if (driver.SelectedIndex != 0 && (!int.TryParse(offset.Text,out var index) ||
                    (wled ? index is <0 or >65525 : index is <1 or >67))) throw new IOException("Offset");
                var args = $"daemon --sender {id} --board {serial}";
                if (driver.SelectedIndex != 0)
                    args = $"daemon --sender {id} {(wled?"--wled":"--pac")} {serial} {int.Parse(offset.Text)}";
                var path = Path.Combine(root,"LedManager.ini");
                if (!File.Exists(path) || !File.Exists(exe) || LedManagerProcess.IsRunning())
                    throw new IOException(L.T("Vérifiez les fichiers et arrêtez LedManager.", "Check files and stop LedManager."));
                if (MessageBox.Show($"{id} → {serial}", L.T("Remplacer le pilote de ce joueur ?", "Replace this player’s driver?"),
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                var backup = path + "." + DateTime.UtcNow.Ticks + ".bak";
                File.Copy(path,backup);
                var ini = IniEditor.Load(path);
                void Set(string key,string value) => ini.Set("CommandSender:"+id,key,value);
                Set("Name",driver.SelectedItem+" "+serial); Set("Executable",Path.GetFileName(exe)); Set("Arguments",args);
                Set("Player",id[1..]); Set("Enabled","true"); Set("Mode","daemon"); Set("UseStdIn","true");
                Set("LineEnding",@"\n"); Set("DryRun","false"); Set("StartupDelayMs","3000");
                ini.Set("PlayerRouting",id[1..],id);
                ini.Save();
                status.Text = L.T("Relancez LedManager. Sauvegarde ", "Restart LedManager. Backup ") + backup;
            }
            catch(Exception e) { status.Text = e.Message; }
        };
    }
}
