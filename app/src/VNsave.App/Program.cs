using System.Runtime.CompilerServices;
using System.Windows;

[assembly: InternalsVisibleTo("VNsave.App.Tests")]
[assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)]

namespace VNsave.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] arguments)
    {
        if (arguments is ["--check", var folder]) return Check(folder);
        var redactor = new SecretRedactor();
        try
        {
            var known = KnownFolders.Windows();
            using var defaults = new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("appsettings.json")!);
            using var runtime = new AppRuntime(Path.Combine(known.Paths["Local"], "VNsave"), defaults.ReadToEnd(), known);
            Theme.Load(runtime.Repository.Root);
            var app = CreateApplication();
            app.DispatcherUnhandledException += (_, e) =>
            {
                string text = runtime.Redactor.FormatError(e.Exception);
                try { runtime.Log.Write(text); } catch (IOException) { }
                MessageBox.Show(text, "Tsuzuri", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            return app.Run(new MainWindow(runtime));
        }
        catch (Exception error) { MessageBox.Show(redactor.FormatError(error), "Tsuzuri", MessageBoxButton.OK, MessageBoxImage.Error); return 1; }
    }

    // "--check <empty folder>": does this exe start? Shows the first window on data of its own, without a sign-in and
    // without Dropbox, writes a picture of it into the folder and closes.
    private static int Check(string folder)
    {
        try
        {
            string[] places = ["Documents", "SavedGames", "Roaming", "Local", "LocalLow", "ProgramFiles", "ProgramFilesX86"];
            using var defaults = new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("appsettings.json")!);
            using var runtime = new AppRuntime(Path.Combine(folder, "data"), defaults.ReadToEnd(), new(places.ToDictionary(p => p, p => Path.Combine(folder, p))), new SignedOut());
            var app = CreateApplication();
            var window = new MainWindow(runtime);
            window.ContentRendered += async (_, _) =>
            {
                double seconds = (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalSeconds;
                while (window.Busy) await Task.Delay(20);
                var picture = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                picture.Render(window);
                var png = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(picture) } };
                using (var file = File.Create(Path.Combine(folder, "window.png"))) png.Save(file);
                File.WriteAllText(Path.Combine(folder, "result.txt"), "shown after " + seconds.ToString("0.00") + " s, " + window.Entries.Count + " games: " + window.StatusText.Text);
                window.Close();
            };
            return app.Run(window);
        }
        catch (Exception error) { File.WriteAllText(Path.Combine(folder, "result.txt"), error.ToString()); return 1; }
    }

    private sealed class SignedOut : ICredentialStore
    {
        public string? Read() => null;
        public void Write(string refreshToken) { }
        public void Delete() { }
    }

    // Menus and tooltips live outside the window, so the styles and colours belong to the application.
    internal static Application CreateApplication()
    {
        var app = new Application();
        app.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(new Uri("/Tsuzuri;component/Styles.xaml", UriKind.Relative)));
        return app;
    }
}
