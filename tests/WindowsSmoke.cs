using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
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
            // Build the actual window (including code-generated navigation), without showing it
            // or triggering startup scanning, update checks or user-facing prompts.
            Settings.Current = new Settings { Language = "en", Theme = "light", ReducedMotion = true, CloseToTray = false };
            Settings.Current.FillDefaults();
            L.Set("en");
            var main = new MainWin();
            main.Build();
            var root = (FrameworkElement)main.W.Content;
            foreach (double width in new[] { 840d, 1200d, 1600d })
            {
                root.Measure(new Size(width, 760));
                root.Arrange(new Rect(0, 0, width, 760));
                root.UpdateLayout();
                Console.WriteLine("PASS window layout: " + width);
            }
            var quick = (Button)main.W.FindName("QaOrg");
            quick.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (((FrameworkElement)main.W.FindName("PageOrg")).Visibility != Visibility.Visible)
                throw new InvalidOperationException("Organizer shortcut failed");
            main.RestorePage("Settings");
            if (((FrameworkElement)main.W.FindName("PageSettings")).Visibility != Visibility.Visible)
                throw new InvalidOperationException("RestorePage failed");
            main.RestorePage("Dash");
            if (((FrameworkElement)main.W.FindName("PageDash")).Visibility != Visibility.Visible)
                throw new InvalidOperationException("Home navigation failed");
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var hits = ((IEnumerable)typeof(MainWin).GetMethod("SearchIndex", flags).Invoke(main, null)).Cast<object>().ToList();
            foreach (string term in new[] { "NavOrg", "NavRam", "NavGame", "NavApps", "NavSettings", "susun", "memori", "nyahpasang", "pentadbir" })
                if (!hits.Any(hit => ((string)hit.GetType().GetField("Keys").GetValue(hit)).IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0))
                    throw new InvalidOperationException("Search index missing: " + term);
            var compact = typeof(MainWin).GetMethod("SetCompact", flags);
            compact.Invoke(main, new object[] { true });
            if (((Border)main.W.FindName("SideBar")).Width != 72) throw new InvalidOperationException("Compact sidebar failed");
            compact.Invoke(main, new object[] { false });
            if (((Border)main.W.FindName("SideBar")).Width != 248) throw new InvalidOperationException("Expanded sidebar failed");
            Console.WriteLine("PASS actual window navigation, quick access, bilingual search index and compact sidebar");
            main.QuitRequested = true;
            main.W.Close();
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { app.Shutdown(); }
    }
}
