using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Kemas
{
    public partial class MainWin
    {
        const string StoreInstallerUrl = "https://github.com/AmzSyafxProject/KEMAS/releases/latest";
        readonly List<WeakReference<Border>> adminStripes = new List<WeakReference<Border>>();

        void ShowStoreAdminInfo()
        {
            if (!AppInfo.IsStore) return;
            Ask(L.T("store_lock_title"), L.T("store_lock_info"), L.T("store_lock_github"), "E72E", false, () =>
            {
                if (!Support.Open(StoreInstallerUrl)) Toast(L.T("store_lock_open_failed"), "E7BA");
            });
        }

        static void SetStripeMotion(Border band, bool enabled)
        {
            var offset = ((DrawingBrush)band.Background).Transform as TranslateTransform;
            offset.BeginAnimation(TranslateTransform.XProperty, null);
            offset.X = 0;
            if (enabled)
            {
                var glide = new DoubleAnimation(0, 16, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = RepeatBehavior.Forever };
                offset.BeginAnimation(TranslateTransform.XProperty, glide);
            }
        }

        void RefreshStoreLockMotion()
        {
            for (int i = adminStripes.Count - 1; i >= 0; i--)
            {
                Border band;
                if (!adminStripes[i].TryGetTarget(out band)) { adminStripes.RemoveAt(i); continue; }
                SetStripeMotion(band, band.IsVisible && band.IsLoaded && !S.ReducedMotion);
            }
        }

        Border StoreLockCard(string action = null, bool compact = false)
        {
            var tile = new DrawingGroup();
            tile.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(20, 224, 154, 54)), null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
            tile.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(115, 224, 154, 54)), null,
                Geometry.Parse("M -8,16 L 0,16 L 16,0 L 8,0 Z M 8,16 L 16,16 L 32,0 L 24,0 Z")));
            tile.ClipGeometry = new RectangleGeometry(new Rect(0, 0, 16, 16));
            tile.Freeze();
            var brush = new DrawingBrush(tile) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute,
                ViewboxUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 16, 16), Viewbox = new Rect(0, 0, 16, 16),
                Stretch = Stretch.Fill, Transform = new TranslateTransform() };
            var stripe = new Border { Name = "StoreLockStripe", Height = compact ? 5 : 7, Background = brush, IsHitTestVisible = false };
            adminStripes.Add(new WeakReference<Border>(stripe));
            stripe.Loaded += (s, e) => SetStripeMotion(stripe, stripe.IsVisible && !S.ReducedMotion);
            stripe.Unloaded += (s, e) => SetStripeMotion(stripe, false);
            stripe.IsVisibleChanged += (s, e) => SetStripeMotion(stripe, stripe.IsLoaded && stripe.IsVisible && !S.ReducedMotion);

            var host = new StackPanel();
            host.Children.Add(stripe);
            var body = new DockPanel { LastChildFill = true, Margin = compact ? new Thickness(10, 7, 10, 8) : new Thickness(14, 10, 14, 11) };
            var padlock = new Path { Data = Geometry.Parse("M 5,9 L 5,6 A 5,5 0 0 1 15,6 L 15,9 M 3,9 L 17,9 L 17,19 L 3,19 Z M 10,13 L 10,16"),
                Width = 16, Height = 16, Stretch = Stretch.Uniform, StrokeThickness = 1.7,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Margin = new Thickness(0, 3, 8, 0), VerticalAlignment = VerticalAlignment.Top };
            padlock.SetResourceReference(Shape.StrokeProperty, "AccentTextBrush");
            DockPanel.SetDock(padlock, Dock.Left); body.Children.Add(padlock);

            var content = new StackPanel();
            var label = new TextBlock { FontWeight = FontWeights.SemiBold, FontSize = compact ? 12.5 : 15, TextWrapping = TextWrapping.Wrap };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            if (string.IsNullOrEmpty(action)) label.SetResourceReference(TextBlock.TextProperty, "L_store_lock_title");
            else label.Text = action + " · " + L.T("store_lock_short");
            content.Children.Add(label);
            if (!compact)
            {
                var note = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, Margin = new Thickness(0, 3, 0, 0) };
                note.SetResourceReference(TextBlock.TextProperty, "L_store_lock_sub");
                note.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                content.Children.Add(note);
            }
            var link = new Button { Style = (Style)W.FindResource("Link"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
            link.SetResourceReference(ContentControl.ContentProperty, "L_store_lock_options");
            link.SetResourceReference(System.Windows.Automation.AutomationProperties.NameProperty, "L_store_lock_options");
            link.Click += (s, e) => ShowStoreAdminInfo();
            content.Children.Add(link);
            body.Children.Add(content);
            host.Children.Add(body);
            var card = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), ClipToBounds = true,
                Margin = compact ? new Thickness(30, 8, 0, 0) : new Thickness(0, 0, 0, 12), Child = host };
            card.SetResourceReference(Border.BackgroundProperty, "AltRowBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            // A rounded mask also clips the moving stripe at the card corners.
            card.SizeChanged += (s, e) => card.Clip = new RectangleGeometry(new Rect(new Point(), e.NewSize), 8, 8);
            return card;
        }
    }
}
