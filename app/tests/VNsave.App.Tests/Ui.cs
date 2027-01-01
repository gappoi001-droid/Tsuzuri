using System.Net;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VNsave.Core.Tests;

// The double asks for this by the name it has in the Core tests.
namespace VNsave.Core.Tests
{
    internal static class HashAndPkceTests
    {
        public static string ReferenceHash(byte[] bytes) { using var stream = new MemoryStream(bytes); return FileHash.ComputeAsync(stream).GetAwaiter().GetResult().ContentHash; }
    }
}

namespace VNsave.App.Tests
{
    // One thread for every window, on a desktop of its own: nothing appears on the screen and no focus is taken.
    internal static class Ui
    {
        private static readonly Lazy<Task<Dispatcher>> Running = new(Start);
        public static async Task RunAsync(Func<Task> test) => await (await (await Running.Value).InvokeAsync(test));

        // A managed STA thread owns a window from its start and can no longer change desktops, so the thread is made by hand.
        private static ThreadStart? body;
        private static Task<Dispatcher> Start()
        {
            var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
            body = () =>
            {
                try
                {
                    var desktop = CreateDesktop("TsuzuriTests", null, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
                    if (desktop == IntPtr.Zero || !SetThreadDesktop(desktop)) throw new System.ComponentModel.Win32Exception();
                    Marshal.ThrowExceptionForHR(OleInitialize(IntPtr.Zero));
                    Program.CreateApplication().ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    ready.SetResult(Dispatcher.CurrentDispatcher);
                }
                catch (Exception error) { ready.SetException(error); return; }
                Dispatcher.Run();
            };
            if (CreateThread(IntPtr.Zero, 0, Marshal.GetFunctionPointerForDelegate(body), IntPtr.Zero, 0, IntPtr.Zero) == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            return ready.Task;
        }

        public static async Task Until(Func<bool> condition, string what, int seconds = 12)
        {
            for (var end = DateTime.UtcNow.AddSeconds(seconds); !condition(); await Task.Delay(15))
                if (DateTime.UtcNow > end) throw new TimeoutException("まだ: " + what);
        }

        public static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match) yield return match;
                foreach (var inner in Find<T>(child)) yield return inner;
            }
        }

        public static void Press(ButtonBase button)
        {
            Assert.True(button.IsEnabled, "押せません: " + (button.Content as string ?? button.Name));
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        public static void Type(UIElement at, System.Windows.Input.Key key)
        {
            var e = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(at)!, 0, key) { RoutedEvent = UIElement.PreviewKeyDownEvent };
            at.RaiseEvent(e);
            if (e.Handled) return;
            e.RoutedEvent = UIElement.KeyDownEvent;
            at.RaiseEvent(e);
        }

        // Set TSUZURI_SHOTS to a folder to get pictures of the window.
        public static void Shoot(FrameworkElement view, string name, double scale = 1)
        {
            if (Environment.GetEnvironmentVariable("TSUZURI_SHOTS") is not { Length: > 0 } folder) return;
            view.UpdateLayout();
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var area = new Rect(0, 0, view.ActualWidth, view.ActualHeight);
                dc.DrawRectangle((Brush)Application.Current.Resources["Wall"], null, area);
                dc.DrawRectangle(new VisualBrush(view) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area }, null, area);
            }
            var bitmap = new RenderTargetBitmap((int)(view.ActualWidth * scale), (int)(view.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
            Directory.CreateDirectory(folder);
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            png.Save(file);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateDesktop(string name, string? device, IntPtr mode, int flags, uint access, IntPtr security);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateThread(IntPtr security, nint stack, IntPtr start, IntPtr parameter, uint flags, IntPtr id);
        [DllImport("ole32.dll")] private static extern int OleInitialize(IntPtr reserved);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SetThreadDesktop(IntPtr desktop);
    }

    // Dropbox as both PCs see it.
    internal sealed class Cloud : IDisposable
    {
        public TempDirectory Files { get; } = new();
        public FakeDropboxHandler Dropbox { get; } = new()
        { TokenEndpointHandler = (_, _) => Task.FromResult(StubHandler.Json(new { access_token = "unit-test-token", token_type = "bearer", expires_in = 14400 })) };
        public void Dispose() { Dropbox.Dispose(); Files.Dispose(); }
    }

    internal sealed class Play : IGameProcess
    {
        // What the player does before the game ends.
        public Func<Task> During { get; set; } = () => Task.CompletedTask;
        public bool Running { get; set; }
        public int Starts { get; private set; }
        public bool IsRunning(string executable) => Running;
        public async Task RunAsync(LocalGame game, CancellationToken ct) { Starts++; await During().WaitAsync(ct); await Task.Delay(1100, ct); }
    }

    // One PC: its folders, its Tsuzuri and its window.
    internal sealed class Pc : IDisposable
    {
        private sealed class Line(Pc pc, HttpMessageHandler dropbox) : DelegatingHandler(dropbox)
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                if (pc.Offline) throw new HttpRequestException("offline");
                if (pc.Hold is { } hold) await hold.Task.WaitAsync(ct);
                return await base.SendAsync(request, ct);
            }
        }
        public const string Config = """{"app_key":"testkey","redirect_host":"127.0.0.1","redirect_ports":[53134],"scopes":[]}""";
        private readonly string folder;
        private readonly Cloud cloud;
        public bool Offline { get; set; }
        // While set, Dropbox does not answer.
        public TaskCompletionSource? Hold { get; set; }
        public MemoryCredentials Credentials { get; } = new() { Value = "refresh" };
        public Play Play { get; } = new();
        public AppRuntime Runtime { get; private set; } = null!;
        public MainWindow Window { get; private set; } = null!;
        public List<string> Opened { get; } = [];

        public Pc(Cloud cloud, string name)
        {
            (this.cloud, folder) = (cloud, cloud.Files.File(name));
            foreach (string place in Places) Directory.CreateDirectory(Path.Combine(folder, place));
        }
        private static readonly string[] Places = ["Documents", "SavedGames", "Roaming", "Local", "LocalLow", "ProgramFiles", "ProgramFilesX86"];
        public string Root => Path.Combine(folder, "app");

        public void Start(double width = 1196, double height = 768)
        {
            Runtime = new(Root, Config, new(Places.ToDictionary(p => p, p => Path.Combine(folder, p))), Credentials, new HttpClient(new Line(this, cloud.Dropbox), false), Play);
            Window = new(Runtime) { Width = width, Height = height, ShowInTaskbar = false, Start = target => Opened.Add(target.FileName + (target.Arguments.Length > 0 ? " " + target.Arguments : "")) };
            Window.Show();
        }
        public Task Ready() => Ui.Until(() => !Window.Busy, "準備");
        public async Task OpenAsync() { Start(); await Ready(); }
        public void Quit() { Window?.Close(); Runtime?.Dispose(); }
        public void Dispose() => Quit();

        public string Exe(string title, string file = "game.exe")
        {
            string path = Path.Combine(folder, "games", title, file);
            if (!File.Exists(path)) { Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(path)!, "savedata")); File.WriteAllBytes(path, [0]); File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(path)!, "data.xp3"), [0]); }
            return path;
        }
        public string SavePath(string title) => Path.Combine(Path.GetDirectoryName(Exe(title))!, "savedata", "slot.sav");
        public void Save(string title, string text) => File.WriteAllText(SavePath(title), text);
        public string Read(string title) => File.ReadAllText(SavePath(title));

        // The question in front, answered by the text on the button.
        public async Task Answer(string choice)
        {
            await Ui.Until(() => Options.Any(b => b.IsLoaded && Name(b) == choice), choice);
            Ui.Press(Options.First(b => Name(b) == choice));
            await Task.Delay(30);
        }
        private static string Name(Button button) => AutomationProperties.GetName(button) is { Length: > 0 } name ? name : button.Content as string ?? "";
        public IEnumerable<Button> Options => Window.Questions.Children.Count == 0 ? [] : Ui.Find<Button>(Window.Questions.Children[^1]);
        public string Question => string.Join("\n", Ui.Find<TextBlock>(Window.Questions).Select(t => t.Text).Concat(Ui.Find<TextBox>(Window.Questions).Select(t => t.Text)));
        public async Task Choose(Button from, string item)
        {
            Ui.Press(from);
            var chosen = Window.Menu!.Items.OfType<MenuItem>().First(i => (string)i.Header == item);
            Assert.True(chosen.IsEnabled, item);
            chosen.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Window.Menu.IsOpen = false;
            await Task.Delay(30);
        }

        public async Task Add(string title)
        {
            Window.PickGame = _ => Exe(title);
            Ui.Press(Window.AddButton);
            await Ui.Until(() => Window.Questions.Children.Count > 0, "登録の画面");
            // A folder that is still empty is offered, but not chosen.
            var folders = Ui.Find<CheckBox>(Window.Questions).ToArray();
            if (folders.All(f => f.IsChecked != true)) folders[0].IsChecked = true;
            await Answer("登録する");
            await Ready();
        }
        public async Task PlayAsync(string title, string save)
        {
            Play.During = () => { Save(title, save); return Task.CompletedTask; };
            Ui.Press(Window.MainButton);
            await Ready();
        }
        public GameEntry Entry => Window.Selected!;
        public string Status => Window.StatusText.Text;
        public string Main => Window.MainText.Text;
    }
}
