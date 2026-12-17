using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using Kemas;

public static class WindowsSmoke
{
    [STAThread]
    public static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            foreach (string theme in new[] { "light", "dark" })
            foreach (string language in new[] { "en", "ms" })
            {
                Window window;
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                    window = (Window)XamlReader.Load(stream);
                Theme.Apply(window.Resources, theme);
                L.Apply(window.Resources, language);
                foreach (var name in new[] { "NavStack", "SearchBox", "HeroGauge", "HomeShortcuts", "QaOrg", "PageClean", "PageOrg", "PageSettings" })
                    if (window.FindName(name) == null) throw new InvalidOperationException("Missing control: " + name);
                Console.WriteLine("PASS XAML: " + theme + " / " + language);
                window.Close();
            }
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { app.Shutdown(); }
    }
}
