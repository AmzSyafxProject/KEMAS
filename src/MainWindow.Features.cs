// KEMAS - main window: features (cleaner, organizer, memory, startup, programs, updates, overlay, dialogs)
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Kemas
{
    public partial class MainWin
    {
        static Brush Hex(string h) { var b = new SolidColorBrush(Col(h)); b.Freeze(); return b; }
        static string Glyph(string hex) { return ((char)Convert.ToInt32(hex, 16)).ToString(); }

        // ================================================================ cleaner rows
        static bool OptionalClean(CleanTarget t)
        {
            return Cleaner.ManualOnly(t);
        }
        void BuildCleanerRows()
        {
            targets = Cleaner.CreateTargets();
            var list = E<StackPanel>("CleanList");
            list.Children.Clear();
            var optional = E<StackPanel>("CleanAdvancedList");
            optional.Children.Clear();
            var sel = S.CleanSelection;
            foreach (var t in targets)
            {
                var row = new Border { Padding = new Thickness(0, 11, 0, 11), BorderThickness = new Thickness(0, 0, 0, 1) };
                row.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var tile = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(10), VerticalAlignment = VerticalAlignment.Center };
                tile.SetResourceReference(Border.BackgroundProperty, "IconTile");
                tile.Child = new TextBlock { Text = Glyph(t.Icon), FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 15, Foreground = (Brush)W.FindResource("CyanBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                g.Children.Add(tile);
                var mid = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                bool lockedRow = false;
                var cb = new CheckBox { FontSize = 15, FontWeight = FontWeights.SemiBold, Style = (Style)W.FindResource("CB") };
                cb.IsChecked = sel != null ? sel.Contains(t.Key) : t.Default;
                if (Cleaner.StoreLocked(t.Key)) { cb.IsChecked = false; cb.IsEnabled = false; cb.ToolTip = L.T("note_admin_needed"); lockedRow = true; }
                cb.Checked += (s, e) => { UpdateSelectedTotal(); QueueSave(); };
                cb.Unchecked += (s, e) => { UpdateSelectedTotal(); QueueSave(); };
                var desc = new TextBlock { FontSize = 14, Margin = new Thickness(30, 3, 0, 0), TextWrapping = TextWrapping.Wrap };
                desc.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                mid.Children.Add(cb); mid.Children.Add(desc);
                if (lockedRow)
                {
                    mid.Children.Add(StoreLockCard(null, true));
                }
                Grid.SetColumn(mid, 1); g.Children.Add(mid);
                var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0), MinWidth = 110 };
                var size = new TextBlock { Text = "-", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = (Brush)W.FindResource("CyanBrush"), HorizontalAlignment = HorizontalAlignment.Right };
                var tag = new TextBlock { FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 0, 0) };
                tag.Foreground = t.Tag == "safe" ? (Brush)W.FindResource("GoodBrush") : t.Tag == "permanent" ? (Brush)W.FindResource("BadBrush") : t.Tag == "deep" ? Hex("#9C8BFF") : (Brush)W.FindResource("WarnBrush");
                right.Children.Add(size); right.Children.Add(tag);
                Grid.SetColumn(right, 2); g.Children.Add(right);
                row.Child = g;
                NameScope.SetNameScope(row, new NameScope());
                row.RegisterName("desc", desc); row.RegisterName("tagtext", tag);
                cb.Tag = row;
                targetChecks[t.Key] = cb;
                targetSizes[t.Key] = size;
                (OptionalClean(t) ? optional : list).Children.Add(row);
            }
            E<Expander>("CleanAdvanced").IsExpanded = targets.Any(t => OptionalClean(t) && targetChecks[t.Key].IsChecked == true);
        }

        void SetTargetSize(CleanTarget t, bool measuredNow = false)
        {
            var l = targetSizes[t.Key];
            if (t.IsDns) l.Text = L.T("refresh_word");
            else if (t.MeasureByDrive) l.Text = L.T("varies_word");
            else if (!scanned && !measuredNow) l.Text = "-";
            else l.Text = t.Size <= 0 ? L.T("clean_word") : Fmt.Size(t.Size);
        }

        void UpdateSelectedTotal()
        {
            if (targets == null) return;
            long sum = 0; int n = 0;
            foreach (var t in targets) if (targetChecks[t.Key].IsChecked == true) { sum += t.Size; n++; }
            TB("SelTotal").FontSize = homeScanState == 2 ? 36 : 20;
            TB("SelTotal").TextWrapping = TextWrapping.Wrap;
            TB("SelTotal").Text = homeScanState == 2 ? string.Format(L.T("selected_total"), Fmt.Size(sum)) : L.T("home_estimate_unavailable");
            TB("SelCount").Text = string.Format(L.T("selected_count"), n, targets.Count);
            bool allStd = targets.Where(t => !OptionalClean(t) && targetChecks[t.Key].IsEnabled).All(t => targetChecks[t.Key].IsChecked == true);
            BT("BtnSelAll").Content = allStd ? L.T("select_none") : L.T("select_all");
        }

        // ================================================================ scan
        /// Puts the last finished scan on screen straight away (clearly dated). A fresh scan replaces it.
        bool ApplyScanCache()
        {
            var c = ScanCache.Load(); DateTime at;
            if (c == null || c.Keys == null || c.Sizes == null || c.Keys.Count != c.Sizes.Count || !DateTime.TryParse(c.At, null, System.Globalization.DateTimeStyles.RoundtripKind, out at)) return false;
            var age = DateTime.UtcNow - at.ToUniversalTime();
            if (age < TimeSpan.Zero || age > TimeSpan.FromHours(24)) return false;
            // Validate the complete snapshot before mutating any current target or UI state.
            var keys = new HashSet<string>(c.Keys, StringComparer.Ordinal);
            if (c.Keys.Count != targets.Count || keys.Count != c.Keys.Count ||
                !keys.SetEquals(targets.Select(t => t.Key)) || c.Sizes.Any(size => size < 0)) return false;
            long total;
            try { total = c.Sizes.Sum(); } catch (OverflowException) { return false; }
            scanned = true;
            for (int i = 0; i < c.Keys.Count; i++)
            {
                var t = targets.First(x => x.Key == c.Keys[i]);
                t.Size = c.Sizes[i];
                SetTargetSize(t);
            }
            junkTotal = total; lastScanAt = at.ToLocalTime();
            TB("JunkText").Text = Fmt.Size(junkTotal);
            TB("JunkSub").Text = string.Format(Tx("From the scan at {0}", "Daripada imbasan pada {0}"), at.ToString("HH:mm"));
            homeScanState = 2; RefreshHomeScan();
            UpdateSelectedTotal(); UpdateHealth();
            return true;
        }

        /// show = run inside the Scan Engine screen (user-started); the silent start-up scan stays inline.
        void StartScan(bool show = false)
        {
            if (busy) { Toast(L.T("please_wait"), "E916"); return; }
            // Starting a new scan invalidates the current displayed estimate.
            // The older complete cache on disk remains dated and untouched.
            scanned = false; junkTotal = -1;
            foreach (var t in targets) { t.Size = 0; targetSizes[t.Key].Text = L.T("scanning_short"); }
            homeScanState = 1; RefreshHomeScan();
            TB("JunkText").Text = "...";
            TB("JunkSub").Text = L.T("scanning");
            TB("TileJunk").Text = "-";
            TB("ScoreDesc").Text = L.T("home_estimate_unavailable");
            UpdateSelectedTotal();
            Log(L.T("scan_start"));
            var c = new Cleaner { SkipRecentTemp = S.SkipRecentTemp };
            activeCleaner = c;
            int done = 0; long found = 0; int withJunk = 0;
            string err = null;
            var measured = new Dictionary<string, long>();
            var watch = Stopwatch.StartNew();
            if (show)
            {
                engMode = "scan";
                ShowOverlay(Tx("Smart Scan", "Imbasan Pintar"), Tx("Measuring each cleanup category. Nothing is deleted during a scan.", "Mengukur setiap kategori pembersihan. Tiada apa dipadam semasa imbasan."),
                    targets.Select(t => Tuple.Create(t.Key, L.T("t_" + t.Key))).ToList());
            }
            Run(() =>
            {
                try
                {
                    // measure several locations at once: most of the time is spent waiting on the disk, not the CPU
                    var opts = new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Math.Min(4, Environment.ProcessorCount)) };
                    System.Threading.Tasks.Parallel.ForEach(targets, opts, (t, state) =>
                    {
                        if (cancelFlag) { state.Stop(); return; }
                        var tt = t;
                        if (show) Ui(() => { SetOvItem(tt.Key, ItemState.Working, L.T("scanning_short")); OvStep(string.Format(Tx("Scanning {0}...", "Mengimbas {0}..."), L.T("t_" + tt.Key).ToLower(L.Culture))); });
                        long size = c.Measure(t);
                        Ui(() =>
                        {
                            // Measurement can finish after Stop, or its callback
                            // may already be queued. Do not publish either result.
                            if (cancelFlag || c.Cancel) return;
                            int k = ++done;
                            tt.Size = size;
                            SetTargetSize(tt, true);
                            E<ProgressBar>("MainProgress").Value = k * 100.0 / targets.Count;
                            TB("StatusText").Text = L.T("scanning") + "  " + L.T("t_" + tt.Key);
                            measured[tt.Key] = size;
                            if (!show) return;
                            if (size > 0 && !tt.IsDns && !tt.MeasureByDrive) { found += size; withJunk++; }
                            SetOvItem(tt.Key, ItemState.Done, tt.IsDns ? L.T("refresh_word") : tt.MeasureByDrive ? L.T("varies_word") : size > 0 ? Fmt.Size(size) : L.T("clean_word"));
                            OvProgress(k * 100.0 / targets.Count);
                            EngCount(k, Fmt.Size(found));
                        });
                    });
                }
                catch (Exception ex) { err = ex is AggregateException && ex.InnerException != null ? ex.InnerException.Message : ex.Message; global::Kemas.Log.Error("Scan", ex); }
            }, () =>
            {
                activeCleaner = null;
                bool complete = !cancelFlag && !c.Cancel && err == null && measured.Count == targets.Count;
                scanned = complete;
                homeScanState = complete ? 2 : 3;
                if (complete)
                {
                    junkTotal = targets.Sum(t => t.Size);
                    TB("JunkText").Text = Fmt.Size(junkTotal);
                    TB("JunkSub").Text = string.Format(L.T("across"), targets.Count);
                    lastScanAt = DateTime.Now;
                    RecordHealthDay();
                    Log(string.Format(L.T("scan_done"), Fmt.Size(junkTotal)));
                    new ScanCache { At = lastScanAt.ToString("o"), Keys = targets.Select(t => t.Key).ToList(), Sizes = targets.Select(t => t.Size).ToList() }.Save();
                }
                else
                {
                    // Partial observations belong only to the run summary.
                    // They are not a complete Cleaner or Home estimate.
                    junkTotal = -1;
                    foreach (var t in targets) { t.Size = 0; SetTargetSize(t); }
                    TB("JunkText").Text = "-";
                    TB("JunkSub").Text = L.T("home_estimate_unavailable");
                    Log(cancelFlag || c.Cancel ? Tx("Scan stopped; estimate unavailable.", "Imbasan dihentikan; anggaran tidak tersedia.") :
                        Tx("Scan incomplete; estimate unavailable.", "Imbasan tidak lengkap; anggaran tidak tersedia."));
                }
                RefreshHomeScan();
                if (show) { EngStage("analyze"); OvStep(Tx("Evaluating cleanup opportunities...", "Menilai peluang pembersihan...")); }
                UpdateSelectedTotal();
                UpdateStats();
                PerfLog.Mark("scan " + measured.Count + "/" + targets.Count + " categories" + (show ? "" : " (silent)"), watch.ElapsedMilliseconds);
                if (!show) return;
                // every category that never ran is marked, so a stopped scan is never shown as complete
                foreach (var t in targets.Where(t => !measured.ContainsKey(t.Key))) SetOvItem(t.Key, ItemState.Skipped, cancelFlag ? L.T("stopped") : L.T("skipped"));
                engDetails.Clear();
                foreach (var t in targets.OrderByDescending(t => measured.ContainsKey(t.Key) ? measured[t.Key] : -1))
                {
                    long size;
                    bool known = measured.TryGetValue(t.Key, out size);
                    engDetails.Add(Tuple.Create(L.T("t_" + t.Key), !known ? L.T("skipped") : t.IsDns ? L.T("refresh_word") : t.MeasureByDrive ? L.T("varies_word") : size > 0 ? Fmt.Size(size) : L.T("clean_word"),
                        !known ? "skip" : size > 0 ? "ok" : "zero"));
                }
                int skipped = targets.Count - measured.Count;
                var chips = new List<Tuple<string, string>> { Tuple.Create(string.Format(Tx("{0} of {1} categories scanned", "{0} daripada {1} kategori diimbas"), measured.Count, targets.Count), skipped > 0 ? "warn" : "good") };
                if (withJunk > 0) chips.Add(Tuple.Create(string.Format(Tx("{0} with junk", "{0} ada sampah"), withJunk), "cyan"));
                chips.Add(Tuple.Create(watch.Elapsed.TotalSeconds.ToString("0.0") + "s", "plain"));
                var notes = new List<Tuple<string, bool>>();
                notes.Add(Tuple.Create(Tx("A scan only measures. Nothing has been deleted; you choose what to clean next.", "Imbasan hanya mengukur. Tiada apa dipadam; anda pilih apa yang hendak dibersihkan."), false));
                if (skipped > 0) notes.Add(Tuple.Create(string.Format(Tx("{0} categories were not scanned{1}. The total covers only the scanned ones.", "{0} kategori tidak diimbas{1}. Jumlah hanya meliputi yang diimbas."), skipped, cancelFlag ? Tx(" because you stopped the scan", " kerana anda menghentikan imbasan") : ""), true));
                if (err != null) notes.Add(Tuple.Create(Tx("Error: ", "Ralat: ") + err, true));
                string outcome = err != null && measured.Count == 0 ? "error" : cancelFlag || c.Cancel ? "cancel" : !complete ? "partial" : "done";
                string title = outcome == "done" ? Tx("Analysis complete", "Analisis selesai") : outcome == "cancel" ? Tx("Scan stopped", "Imbasan dihentikan") : outcome == "error" ? Tx("Scan failed", "Imbasan gagal") : Tx("Scan partly complete", "Imbasan separa selesai");
                string sub = !complete ? Tx("Results are incomplete. Scan again before relying on the estimate.", "Hasil tidak lengkap. Imbas semula sebelum menggunakan anggaran.") :
                    found > 0 ? Tx("Cleanup opportunities found. Review them before anything is removed.", "Peluang pembersihan dijumpai. Semak dahulu sebelum apa-apa dibuang.") : Tx("Nothing worth cleaning right now.", "Tiada yang perlu dibersihkan buat masa ini.");
                engAgain = () => StartScan(true);
                ShowDone(title, outcome == "error" ? err : sub, found, false, Tx("Space identified", "Ruang dikenal pasti"), chips, notes, outcome);
            });
        }

        // ================================================================ clean
        public void RequestClean(bool smart)
        {
            if (busy) { Toast(L.T("please_wait"), "E916"); return; }
            var sel = targets.Where(t => targetChecks[t.Key].IsChecked == true).ToList();
            bool trim = smart && S.TrimRamOnSmart;
            if (sel.Count == 0 && !trim) { Toast(L.T("nothing_ticked"), "E7BA"); return; }
            if (!S.ConfirmClean && !sel.Any(OptionalClean)) { StartClean(sel, trim); return; }
            string names = string.Join(", ", sel.Select(t => L.T("t_" + t.Key)));
            string msg = string.Format(L.T("confirm_clean_d"), names);
            if (trim) msg += " " + L.T("confirm_trim");
            if (trim || sel.Any(t => Cleaner.IsDeep(t))) msg += "\n\n" + L.T("known_wall");
            if (sel.Any(t => t.Key == "recycle")) msg += "\n\n" + L.T("confirm_recycle");
            if (sel.Any(t => t.Key == "winold") && System.IO.Directory.Exists(Cleaner.WinOld)) msg += "\n\n" + L.T("deep_confirm_winold");
            if (sel.Any(t => t.Slow)) msg += "\n\n" + L.T("slow_note");
            if (sel.Any(t => t.Key == "browser") && Cleaner.BrowserRunning()) msg += "\n\n" + L.T("confirm_browser");
            msg += "\n\n" + L.T("confirm_safe");
            Ask(smart ? L.T("confirm_smart") : L.T("confirm_clean"), msg, L.T("clean_now"), "E74D", false, () => StartClean(sel, trim));
        }

        public void RequestDeepClean()
        {
            if (busy) { Toast(L.T("please_wait"), "E916"); return; }
            Go("NavClean");
            var advanced = E<Expander>("CleanAdvanced");
            advanced.IsExpanded = true;
            advanced.BringIntoView();
        }

        // ================================================================ what's new
        static readonly string[][] WhatsNewItems =
        {
            new[] { "E80F", "w411home" },
            new[] { "E721", "w411scan" },
            new[] { "E777", "w411undo" },
            new[] { "E713", "w411safe" },
            new[] { "E72E", "w411store" },
        };

        /// Returns true when the welcome screen was opened (first run).
        bool CheckWhatsNew()
        {
            string seen = S.LastSeenVersion ?? "";
            bool used = S.CleanCount > 0 || !string.IsNullOrEmpty(S.LastClean);
            bool upgraded = seen != AppInfo.Version && (seen.Length > 0 || App.JustUpdated || used);
            if (seen != AppInfo.Version) { S.LastSeenVersion = AppInfo.Version; QueueSave(); }
            if (!S.WelcomeDone && !upgraded && !used && seen.Length == 0) { ShowWelcome(); return true; }
            if (!S.WelcomeDone) { S.WelcomeDone = true; QueueSave(); }     // existing users never see the first-run tour
            if (upgraded) Delay(900, ShowWhatsNew);
            return false;
        }

        // ================================================================ welcome (first run)
        int welcomeStep;

        void ShowWelcome()
        {
            loadingUi = true;
            E<RadioButton>(S.Language == "ms" ? "WLangMs" : "WLangEn").IsChecked = true;
            E<RadioButton>(S.Theme == "light" ? "WThemeLight" : S.Theme == "system" ? "WThemeSystem" : "WThemeDark").IsChecked = true;
            E<CheckBox>("WStartup").IsChecked = true;
            E<CheckBox>("WAuto").IsChecked = false;
            loadingUi = false;
            E<Image>("WLogo").Source = Logo.Image();
            WelcomeTexts();
            welcomeStep = 0;
            ShowWelcomeStep(0, 0);
            var layer = E<Grid>("WelcomeLayer");
            layer.Visibility = Visibility.Visible;
            layer.BeginAnimation(UIElement.OpacityProperty, Anim(0, 1, 260));
            var sc = (ScaleTransform)E<Border>("WelcomeCard").RenderTransform;
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(0.92, 1, 420, new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut }));
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(0.92, 1, 420, new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut }));
            if (!S.ReducedMotion)
            {
                var bob = new DoubleAnimation(0, -6, TimeSpan.FromSeconds(1.8)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
                ((TranslateTransform)E<Image>("WLogo").RenderTransform).BeginAnimation(TranslateTransform.YProperty, bob);
            }
            BT("BtnWNext").Focus();
        }

        void WelcomeTexts()
        {
            string name = string.IsNullOrWhiteSpace(S.DisplayName) ? UserName.Detect() : S.DisplayName.Trim();
            TB("WHello").Text = string.Format(L.T("greet"), name);
            BT("BtnWNext").Content = welcomeStep == 0 ? L.T("wel_start") : welcomeStep == 1 ? L.T("wel_continue") : L.T("wel_finish");
        }

        void ShowWelcomeStep(int i, int dir)
        {
            welcomeStep = i;
            for (int k = 0; k < 3; k++)
            {
                var p = E<FrameworkElement>("WStep" + k);
                p.Visibility = k == i ? Visibility.Visible : Visibility.Collapsed;
                // brand rail: done steps get a check, the current one the gradient, the rest stay quiet
                var num = E<Border>("WNum" + k); var nt = TB("WNumT" + k); var lbl = TB("WStepT" + k);
                if (k < i) { num.Background = Hex("#22B573"); nt.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"); nt.Text = "\uE73E"; nt.FontSize = 12.5; }
                else { num.Background = k == i ? (Brush)W.FindResource("NavPill") : new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)); nt.FontFamily = W.FontFamily; nt.Text = (k + 1).ToString(); nt.FontSize = 14; }
                num.BorderThickness = new Thickness(k == i ? 0 : 0);
                lbl.Foreground = new SolidColorBrush(k == i ? Colors.White : k < i ? Color.FromRgb(0xC8, 0xD4, 0xEE) : Color.FromRgb(0x7F, 0x93, 0xB8));
            }
            var cur = E<FrameworkElement>("WStep" + i);
            if (!S.ReducedMotion && dir != 0)
            {
                var tt = cur.RenderTransform as TranslateTransform;
                if (tt == null) { tt = new TranslateTransform(); cur.RenderTransform = tt; }
                tt.BeginAnimation(TranslateTransform.XProperty, Anim(28 * dir, 0, 360, new QuinticEase { EasingMode = EasingMode.EaseOut }));
                cur.BeginAnimation(UIElement.OpacityProperty, Anim(0, 1, 260));
            }
            if (i == 2 && !S.ReducedMotion)
            {
                var sc = (ScaleTransform)E<Border>("WDoneBadge").RenderTransform;
                sc.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(0.4, 1, 520, new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut }));
                sc.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(0.4, 1, 520, new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut }));
            }
            var prog = E<Border>("WProgress"); double pw = 40 * (i + 1);
            if (S.ReducedMotion) prog.Width = pw; else prog.BeginAnimation(FrameworkElement.WidthProperty, Anim(double.IsNaN(prog.Width) ? 40 : prog.ActualWidth > 0 ? prog.ActualWidth : prog.Width, pw, 320));
            BT("BtnWBack").Visibility = i == 0 ? Visibility.Collapsed : Visibility.Visible;
            BT("BtnWSkip").Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
            WelcomeTexts();
        }

        void WelcomeNext()
        {
            if (welcomeStep < 2) { ShowWelcomeStep(welcomeStep + 1, 1); return; }
            FinishWelcome(true);
        }

        void FinishWelcome(bool applyChoices)
        {
            if (applyChoices)
            {
                bool startup = E<CheckBox>("WStartup").IsChecked == true;
                if (startup != S.StartWithWindows && Tasks.SetStartup(startup)) S.StartWithWindows = startup;
                if (E<CheckBox>("WAuto").IsChecked == true && S.AutoClean == "off" && Tasks.SetAutoClean("weekly")) S.AutoClean = "weekly";
            }
            S.WelcomeDone = true;
            SaveNow();
            LoadSettingsIntoUi();
            var layer = E<Grid>("WelcomeLayer");
            var a = Anim(1, 0, 240);
            a.Completed += (s, e) =>
            {
                layer.Visibility = Visibility.Collapsed;
                ((TranslateTransform)E<Image>("WLogo").RenderTransform).BeginAnimation(TranslateTransform.YProperty, null);
            };
            layer.BeginAnimation(UIElement.OpacityProperty, a);
            Delay(350, () => { if (!scanned && !busy) StartScan(); });
            Delay(1600, OfferInstall);
        }

        void ShowWhatsNew()
        {
            TB("WnVersion").Text = "v" + AppInfo.Version;
            TB("WnTitle").Text = string.Format(L.T("wn_title"), AppInfo.Version);
            TB("WnSub").Text = L.T("wn_sub");
            var list = E<StackPanel>("WnList");
            list.Children.Clear();
            int i = 0;
            foreach (var it in WhatsNewItems)
            {
                if (it[1] == "w411store" && !AppInfo.IsStore) continue;
                var row = new Grid { Margin = new Thickness(0, 12, 0, 0), Opacity = S.ReducedMotion ? 1 : 0 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                var tile = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Top };
                tile.SetResourceReference(Border.BackgroundProperty, "IconTile");
                var wnIc = new TextBlock { Text = Glyph(it[0]), FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 17, Foreground = Hex("#9C8BFF"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var wnHost = new Grid(); wnHost.Children.Add(wnIc); tile.Child = wnHost; Icons.Upgrade(wnIc, it[0], 20);
                row.Children.Add(tile);
                var txt = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                var t1 = new TextBlock { Text = L.T(it[1] + "_t"), FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
                t1.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                var t2 = new TextBlock { Text = L.T(it[1] + "_d"), FontSize = 14, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap };
                t2.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                txt.Children.Add(t1); txt.Children.Add(t2);
                Grid.SetColumn(txt, 1); row.Children.Add(txt);
                list.Children.Add(row);
                if (!S.ReducedMotion)
                {
                    var tt = new TranslateTransform(0, 12); row.RenderTransform = tt;
                    var fade = Anim(0, 1, 380); fade.BeginTime = TimeSpan.FromMilliseconds(260 + i * 110);
                    var rise = Anim(12, 0, 460, new QuinticEase { EasingMode = EasingMode.EaseOut }); rise.BeginTime = fade.BeginTime;
                    row.BeginAnimation(UIElement.OpacityProperty, fade);
                    tt.BeginAnimation(TranslateTransform.YProperty, rise);
                }
                i++;
            }
            var layer = E<Grid>("WhatsNewLayer");
            layer.Visibility = Visibility.Visible;
            layer.BeginAnimation(UIElement.OpacityProperty, Anim(0, 1, 200));
            var sc = (ScaleTransform)E<Border>("WhatsNewCard").RenderTransform;
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(0.9, 1, 360, new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut }));
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(0.9, 1, 360, new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut }));
            if (!S.ReducedMotion)
            {
                var rot = (RotateTransform)TB("WnSpark").RenderTransform;
                var spin = new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900)) { BeginTime = TimeSpan.FromMilliseconds(150), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                rot.BeginAnimation(RotateTransform.AngleProperty, spin);
            }
            BT("BtnWnTry").Focus();
        }

        void CloseWhatsNew(bool tryDeep)
        {
            var layer = E<Grid>("WhatsNewLayer");
            var a = Anim(1, 0, 180);
            a.Completed += (s, e) => layer.Visibility = Visibility.Collapsed;
            layer.BeginAnimation(UIElement.OpacityProperty, a);
            if (tryDeep) E<RadioButton>("NavDoctor").IsChecked = true;
        }

        // ================================================================ road to 100
        string roadSig;

        void UpdateRoad(int score)
        {
            string sig = score + "|" + penJunkStd + "|" + penJunkDeep + "|" + penDisk + "|" + penRam + "|" + Fmt.Size(junkStd) + "|" + Fmt.Size(junkDeep) + "|" + busy + "|" + S.Language;
            if (sig == roadSig) return;
            roadSig = sig;
            int toGo = 100 - score;
            TB("RoadToGo").Text = toGo <= 0 ? L.T("road_perfect_chip") : string.Format(L.T("road_togo"), toGo);
            var list = E<StackPanel>("RoadList");
            list.Children.Clear();
            if (!scanned)
            {
                list.Children.Add(RoadRow("E721", L.T("road_scan"), L.T("road_scan_d"), 0, L.T("scan_again"), () => StartScan(true), false));
                return;
            }
            list.Children.Add(RoadRow("E74D", L.T("road_junk"), penJunkStd > 0 ? string.Format(L.T("road_junk_d"), Fmt.Size(junkStd)) : L.T("road_junk_ok"),
                penJunkStd, L.T("smart"), () => RequestClean(true), penJunkStd == 0));
            list.Children.Add(RoadRow("E945", L.T("road_deep"), penJunkDeep > 0 ? string.Format(L.T("road_deep_d"), Fmt.Size(junkDeep)) : L.T("road_deep_ok"),
                penJunkDeep, L.T("deep_btn"), () => { E<RadioButton>("NavClean").IsChecked = true; RequestDeepClean(); }, penJunkDeep == 0));
            list.Children.Add(RoadRow("EDA2", L.T("road_disk"), penDisk > 0 ? string.Format(L.T("road_disk_d"), diskPct) : string.Format(L.T("road_disk_ok"), diskPct),
                penDisk, L.T("road_disk_btn"), () => E<RadioButton>("NavApps").IsChecked = true, penDisk == 0));
            list.Children.Add(RoadRow("E9D9", L.T("road_ram"), penRam > 0 ? string.Format(L.T("road_ram_d"), ramPct) : string.Format(L.T("road_ram_ok"), ramPct),
                penRam, L.T("road_ram_btn"), () => E<RadioButton>("NavRam").IsChecked = true, penRam == 0));
            if (toGo <= 0)
            {
                var done = new TextBlock { Text = L.T("road_perfect"), FontSize = 14, Margin = new Thickness(2, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
                done.Foreground = (Brush)W.FindResource("GoodBrush");
                list.Children.Add(done);
            }
        }

        FrameworkElement RoadRow(string icon, string title, string desc, int points, string action, Action onClick, bool ok)
        {
            var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var tile = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), VerticalAlignment = VerticalAlignment.Center };
            if (ok) tile.Background = Hex("#2621C98A"); else tile.SetResourceReference(Border.BackgroundProperty, "IconTile");
            tile.Child = new TextBlock { Text = Glyph(ok ? "E73E" : icon), FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 15.5,
                Foreground = ok ? (Brush)W.FindResource("GoodBrush") : Hex("#9C8BFF"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            g.Children.Add(tile);
            var mid = new StackPanel { Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var t1 = new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            t1.SetResourceReference(TextBlock.ForegroundProperty, ok ? "MutedBrush" : "TextBrush");
            var t2 = new TextBlock { Text = desc, FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) };
            t2.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            mid.Children.Add(t1); mid.Children.Add(t2);
            Grid.SetColumn(mid, 1); g.Children.Add(mid);
            if (!ok)
            {
                var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (points > 0)
                    right.Children.Add(new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 10, 0), Background = Hex("#2622C4F0"), VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock { Text = "+" + points, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)W.FindResource("CyanBrush") } });
                var b = new Button { Content = action, Style = (Style)W.FindResource("Ghost"), Height = 32, Padding = new Thickness(14, 0, 14, 0), FontSize = 14, IsEnabled = !busy };
                b.Click += (s, e) => onClick();
                right.Children.Add(b);
                Grid.SetColumn(right, 2); g.Children.Add(right);
            }
            return g;
        }

        // ================================================================ PC doctor (rule-based on real measurements)
        void RunDoctor()
        {
            var list = E<StackPanel>("DocList");
            int issues = 0;
            List<StartupItem> st = null; int dlCount = 0;
            Bg("doctor", () =>
            {
                try { st = Startup.List(); foreach (var it in st) it.Tag = it.Enabled ? StartupImpact.Level(it) : 0; } catch { st = new List<StartupItem>(); }
                try { dlCount = Directory.EnumerateFiles(KnownFolders.Downloads).Count(); } catch { }
            }, () =>
            {
                list.Children.Clear();
                Action<string, bool, string, string, string, Action> add = (icon, bad, title, desc, src, act) =>
                {
                    if (bad) issues++;
                    list.Children.Add(RoadRow(icon, title, desc + "\n" + string.Format(L.T("doc_src"), src), 0, L.T("btn_review"), act, !bad));
                };
                int en = st.Count(x => x.Enabled), hi = st.Count(x => x.Enabled && x.Tag == 3);
                bool sb = en >= 6 || hi >= 2;
                add("E7E8", sb, L.T("doc_startup"), sb ? string.Format(L.T("doc_startup_bad"), en, hi) : string.Format(L.T("doc_startup_ok"), en), L.T("doc_startup_src"), () => E<RadioButton>("NavStartup").IsChecked = true);
                string dn = "C:"; int freePct = 100 - diskPct;
                try { dn = System.IO.Path.GetPathRoot(Environment.SystemDirectory).TrimEnd('\\'); } catch { }
                bool db = freePct < 15;
                add("EDA2", db, L.T("doc_disk"), string.Format(L.T(db ? "doc_disk_bad" : "doc_disk_ok"), freePct, dn), string.Format(L.T("doc_disk_src"), dn), () => E<RadioButton>("NavMap").IsChecked = true);
                bool rb = ramPct > 85;
                add("E9D9", rb, L.T("doc_ram"), string.Format(L.T(rb ? "doc_ram_bad" : "doc_ram_ok"), ramPct), L.T("doc_ram_src"), () => E<RadioButton>("NavRam").IsChecked = true);
                bool jb = scanned && junkTotal > 500L * 1024 * 1024;
                add("E74D", jb, L.T("doc_junk"), jb ? string.Format(L.T("doc_junk_bad"), Fmt.Size(junkTotal)) : L.T("doc_junk_ok"), L.T("doc_junk_src"), () => E<RadioButton>("NavClean").IsChecked = true);
                bool lb = dlCount > 100;
                add("E8B7", lb, L.T("doc_dl"), string.Format(L.T(lb ? "doc_dl_bad" : "doc_dl_ok"), dlCount), L.T("doc_dl_src"), () => E<RadioButton>("NavOrg").IsChecked = true);
                TB("DocCount").Text = issues == 0 ? L.T("doc_none") : string.Format(L.T("doc_n"), issues);
                TB("DocCountSub").Text = L.T(issues == 0 ? "doc_none_d" : "doc_some_d");
            });
        }

        // ================================================================ storage map
        StorageReport mapRep;
        static readonly string[] MapColors = { "#3978F6", "#8B78F6", "#43C6C0", "#ED626B", "#F4AE43", "#27B77A", "#5B8DFF", "#A38AFF", "#9AA3B5" };
        void ScanMap()
        {
            if (busy) return;
            TB("MapHint").Text = L.T("map_scanning"); TB("MapHint").Visibility = Visibility.Visible;
            E<Canvas>("MapCanvas").Children.Clear();
            StorageReport r = null;
            BT("BtnMapScan").IsEnabled = false;
            Run(() => { r = StorageMap.Scan(() => cancelFlag); }, () =>
            {
                BT("BtnMapScan").IsEnabled = true;
                mapRep = r; if (r == null) return;
                TB("MapHint").Visibility = Visibility.Collapsed;
                TB("MapSub").Text = string.Format(L.T("map_sub_d"), r.Drive, Fmt.Size(r.Used), Fmt.Size(r.Total));
                DrawMap(); DrawOverview();
                var big = E<StackPanel>("MapBigList"); big.Children.Clear();
                if (r.Biggest.Count == 0) { var t = new TextBlock { Text = L.T("map_big_none"), FontSize = 14, TextWrapping = TextWrapping.Wrap }; t.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush"); big.Children.Add(t); }
                foreach (var f in r.Biggest)
                {
                    var g = new Grid { Margin = new Thickness(0, 6, 0, 6), Cursor = System.Windows.Input.Cursors.Hand, Background = Brushes.Transparent, ToolTip = f.Path };
                    var n = new TextBlock { Text = f.Name, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 70, 0) };
                    n.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                    var sz = new TextBlock { Text = Fmt.Size(f.Bytes), FontSize = 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right };
                    sz.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                    g.Children.Add(n); g.Children.Add(sz);
                    var path = f.Path;
                    g.MouseLeftButtonUp += (s, e) => { try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { } };
                    big.Children.Add(g);
                }
                ShowMapHistory();
            });
        }

        void DrawMap()
        {
            var cv = E<Canvas>("MapCanvas"); cv.Children.Clear();
            if (mapRep == null || cv.ActualWidth < 50 || cv.ActualHeight < 50) return;
            var blocks = mapRep.Blocks.Select(b => Tuple.Create(b.Key, (double)b.Bytes, b.Path)).ToList();
            blocks.Add(Tuple.Create("free", (double)mapRep.Free, (string)null));
            var rects = new List<Tuple<Tuple<string, double, string>, Rect>>();
            Split(blocks, new Rect(0, 0, cv.ActualWidth, cv.ActualHeight), rects);
            int ci = 0;
            foreach (var r in rects)
            {
                var b = r.Item1; var rc = r.Item2;
                if (rc.Width < 6 || rc.Height < 6) continue;
                bool free = b.Item1 == "free";
                var col = (Color)ColorConverter.ConvertFromString(free ? "#9AA3B5" : MapColors[ci++ % MapColors.Length]);
                var bd = new Border { Width = rc.Width - 6, Height = rc.Height - 6, CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 10), BorderThickness = new Thickness(1),
                    Background = new SolidColorBrush(Color.FromArgb((byte)(free ? 0x14 : Theme.IsDark ? 0x55 : 0x30), col.R, col.G, col.B)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, col.R, col.G, col.B)) };
                var sp = new StackPanel();
                var t1 = new TextBlock { Text = L.T("mb_" + b.Item1), FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
                t1.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                var t2 = new TextBlock { Text = Fmt.Size(b.Item2), FontSize = 14 };
                t2.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                sp.Children.Add(t1); if (rc.Height > 54) sp.Children.Add(t2);
                bd.Child = sp;
                if (!string.IsNullOrEmpty(b.Item3)) { var p = b.Item3; bd.Cursor = System.Windows.Input.Cursors.Hand; bd.ToolTip = p; bd.MouseLeftButtonUp += (s, e) => { try { Process.Start("explorer.exe", "\"" + p + "\""); } catch { } }; }
                Canvas.SetLeft(bd, rc.X + 3); Canvas.SetTop(bd, rc.Y + 3);
                cv.Children.Add(bd);
            }
        }

        // binary split treemap: halves by total size along the longer side
        static void Split(List<Tuple<string, double, string>> items, Rect r, List<Tuple<Tuple<string, double, string>, Rect>> outp)
        {
            if (items.Count == 0) return;
            if (items.Count == 1) { outp.Add(Tuple.Create(items[0], r)); return; }
            double total = items.Sum(x => x.Item2); if (total <= 0) return;
            double acc = 0; int cut = 1;
            for (int i = 0; i < items.Count - 1; i++) { acc += items[i].Item2; cut = i + 1; if (acc >= total / 2) break; }
            var a = items.Take(cut).ToList(); var b = items.Skip(cut).ToList();
            double fa = a.Sum(x => x.Item2) / total;
            if (r.Width >= r.Height)
            { double w = r.Width * fa; Split(a, new Rect(r.X, r.Y, w, r.Height), outp); Split(b, new Rect(r.X + w, r.Y, r.Width - w, r.Height), outp); }
            else
            { double h = r.Height * fa; Split(a, new Rect(r.X, r.Y, r.Width, h), outp); Split(b, new Rect(r.X, r.Y + h, r.Width, r.Height - h), outp); }
        }

        void ShowMapHistory()
        {
            List<StorageDay> days;
            try { var d = new DriveInfo(System.IO.Path.GetPathRoot(Environment.SystemDirectory)); days = StorageHistory.Record(d.TotalSize - d.AvailableFreeSpace); } catch { return; }
            var pl = E<System.Windows.Shapes.Polyline>("MapHistLine"); var pts = new PointCollection();
            if (days.Count >= 2)
            {
                double mn = days.Min(x => x.UsedGB), mx = days.Max(x => x.UsedGB), sp = Math.Max(0.5, mx - mn);
                for (int i = 0; i < days.Count; i++) pts.Add(new Point(i * 254.0 / (days.Count - 1) + 1, 64 - (days[i].UsedGB - mn) / sp * 58));
                var first = days[0]; double diff = days[days.Count - 1].UsedGB - first.UsedGB;
                DateTime fd; DateTime.TryParse(first.Day, out fd);
                TB("MapHistText").Text = string.Format(L.T("map_hist_d"), days[days.Count - 1].UsedGB.ToString("0.0") + " GB", (diff >= 0 ? "+" : "") + diff.ToString("0.0") + " GB", fd.ToString("d MMM", L.Culture));
            }
            else TB("MapHistText").Text = L.T("map_hist_first");
            pl.Points = pts;
        }

        // ================================================================ recovery centre
        void RefreshHistory()
        {
            var items = History.Load();
            var list = E<StackPanel>("RecList"); list.Children.Clear();
            var home = E<StackPanel>("RecentList"); home.Children.Clear();
            TB("RecEmpty").Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TB("RecentEmpty").Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            string latestOrg = Organizer.LastUndoFile();
            foreach (var h in items.Take(60)) list.Children.Add(HistRow(h, latestOrg, true));
            foreach (var h in items.Take(4)) home.Children.Add(HistRow(h, latestOrg, false));
        }

        string HistTime(HistEntry h)
        {
            DateTime t; if (!DateTime.TryParse(h.Time, out t)) return h.Time;
            return t.Date == DateTime.Today ? L.T("today") + ", " + t.ToString("HH:mm") : t.ToString("d MMM, HH:mm", L.Culture);
        }

        FrameworkElement HistRow(HistEntry h, string latestOrg, bool full)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 0) };
            var line = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, full ? 12 : 8, 0, full ? 12 : 8), Child = g };
            line.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            if (full) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            int c = 0;
            if (full)
            {
                var tt = new TextBlock { Text = HistTime(h), FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
                tt.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush"); g.Children.Add(tt); c = 1;
            }
            var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var t1 = new TextBlock { Text = h.Title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            t1.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var t2 = new TextBlock { Text = h.Detail + (full ? "" : "  ·  " + HistTime(h)), FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis };
            t2.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            mid.Children.Add(t1); mid.Children.Add(t2);
            Grid.SetColumn(mid, c); g.Children.Add(mid);
            if (!full) return line;

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            bool canUndo = !h.Undone && ((h.Undo.StartsWith("org:") && h.Undo.Substring(4) == latestOrg && File.Exists(latestOrg)) || h.Undo.StartsWith("startup:"));
            string pill = h.Undone ? L.T("rec_undone") : canUndo ? L.T("rec_can_undo") : L.T("rec_no_undo");
            var pb = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var pt = new TextBlock { Text = pill, FontSize = 12.5, FontWeight = FontWeights.SemiBold };
            if (canUndo) { pb.Background = Hex("#2227B77A"); pt.Foreground = (Brush)W.FindResource("GoodBrush"); }
            else { pb.SetResourceReference(Border.BackgroundProperty, "HoverBrush"); pt.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush"); }
            pb.Child = pt; right.Children.Add(pb);
            Button b = null;
            if (canUndo) { b = new Button { Content = L.T("rec_undo") }; b.Click += (s, e) => UndoHistory(h); }
            else if (!string.IsNullOrEmpty(h.Receipt)) { b = new Button { Content = L.T("rec_receipt") }; b.Click += (s, e) => Ask(h.Title + "  ·  " + HistTime(h), h.Detail + "\n\n" + h.Receipt.Trim(), "OK", "E9F9", false, null); }
            if (b != null) { b.Style = (Style)W.FindResource("Ghost"); b.Height = 32; b.Padding = new Thickness(14, 0, 14, 0); b.FontSize = 14; b.IsEnabled = !busy; right.Children.Add(b); }
            Grid.SetColumn(right, c + 1); g.Children.Add(right);
            return line;
        }

        void UndoHistory(HistEntry h)
        {
            if (h.Undo.StartsWith("org:")) { RequestUndo(); return; }
            if (h.Undo.StartsWith("startup:"))
            {
                var a = h.Undo.Substring(8).Split('|');
                var item = Startup.List().FirstOrDefault(x => x.Name == a[0]);
                if (item == null) { Toast(L.T("startup_fail_item"), "E7BA"); return; }
                if (item.StoreAdminLocked) { ShowStoreAdminInfo(); return; }
                bool want = a.Length > 1 && a[1] == "1";
                try
                {
                    Startup.SetEnabled(item, want);
                    History.MarkUndone(h.Undo);
                    History.Add("undo", L.T("hist_undo_startup"), string.Format(want ? L.T("startup_enabled") : L.T("startup_disabled"), item.Name));
                    Toast(string.Format(want ? L.T("startup_enabled") : L.T("startup_disabled"), item.Name), "E73E");
                    startupLoaded = false;
                }
                catch (Exception ex) { Toast(L.T("startup_fail_item"), "E7BA"); global::Kemas.Log.Error("Undo startup", ex); }
                RefreshHistory();
            }
        }

        // ================================================================ support KEMAS (optional tip, opens checkout in browser)
        void OpenSupportLink(string url)
        {
            if (!Support.Open(url)) Toast(L.T("help_no_mail"), "E7BA");
        }

        // ================================================================ help & support
        void ShowSupport()
        {
            TB("RepEmailLine").Text = string.Format(L.T("help_email_line"), Support.Email);
            var layer = E<Grid>("SupportLayer");
            layer.Visibility = Visibility.Visible;
            layer.BeginAnimation(UIElement.OpacityProperty, Anim(0, 1, 180));
            var sc = (ScaleTransform)E<Border>("SupportCard").RenderTransform;
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(0.94, 1, 280, new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut }));
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(0.94, 1, 280, new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut }));
            E<TextBox>("RepMessage").Focus();
        }

        void CloseSupport()
        {
            var layer = E<Grid>("SupportLayer");
            var a = Anim(1, 0, 160);
            a.Completed += (s, e) => layer.Visibility = Visibility.Collapsed;
            layer.BeginAnimation(UIElement.OpacityProperty, a);
        }

        string RepCategory
        {
            get { return E<RadioButton>("RepIdea").IsChecked == true ? "Suggestion" : E<RadioButton>("RepQuestion").IsChecked == true ? "Question" : "Problem report"; }
        }

        void SendReport(bool gmail)
        {
            string msg = E<TextBox>("RepMessage").Text;
            bool diag = E<CheckBox>("RepDiag").IsChecked == true;
            if (string.IsNullOrWhiteSpace(msg)) { Toast(L.T("help_empty"), "E7BA"); E<TextBox>("RepMessage").Focus(); return; }
            string url = gmail ? Support.GmailUrl(RepCategory, msg, diag) : Support.MailtoUrl(RepCategory, msg, diag);
            if (Support.Open(url))
            {
                Toast(gmail ? L.T("help_opened_gmail") : L.T("help_opened_mail"), "E73E");
                E<TextBox>("RepMessage").Clear();
                CloseSupport();
            }
            else
            {
                CopyReport();
                Toast(L.T("help_no_mail"), "E7BA");
            }
        }

        void CopyReport()
        {
            string text = "To: " + Support.Email + "\r\nSubject: " + Support.Subject(RepCategory) + "\r\n\r\n" +
                          Support.Body(RepCategory, E<TextBox>("RepMessage").Text, E<CheckBox>("RepDiag").IsChecked == true, 2500).Replace("\n", "\r\n");
            try { Clipboard.SetText(text); Toast(L.T("help_copied"), "E8C8"); }
            catch (Exception ex) { global::Kemas.Log.Error("Clipboard", ex); }
        }

        void StartClean(List<CleanTarget> sel, bool trim)
        {
            var items = sel.Select(t => Tuple.Create(t.Key, L.T("t_" + t.Key))).ToList();
            if (trim) items.Add(Tuple.Create("ram", L.T("free_ram_item")));
            var c = new Cleaner { SkipRecentTemp = S.SkipRecentTemp, RemoveLockedAtRestart = S.RemoveLockedAtRestart };
            var results = new List<CleanResult>();
            long ram = -1;
            bool browserOpen = sel.Any(t => t.Key == "browser") && Cleaner.BrowserRunning();
            int total = items.Count, i = 0;
            var watch = Stopwatch.StartNew();
            RunMaintenance(() =>
            {
                engMode = "clean";
                activeCleaner = c;
                ShowOverlay(L.T("ov_clean"), L.T("ov_clean_d"), items);
                Log(L.T("clean_start"));
            }, () =>
            {
                foreach (var t in sel)
                {
                    var tt = t;
                    if (cancelFlag)
                    {
                        results.Add(new CleanResult { Key = t.Key, State = ItemState.Skipped, Notes = { "note_stopped" } });
                        Ui(() => SetOvItem(tt.Key, ItemState.Skipped, L.T("stopped")));
                        continue;
                    }
                    Ui(() => { SetOvItem(tt.Key, ItemState.Working, L.T("cleaning")); OvTrack(tt.Key, i * 100.0 / total, 100.0 / total, tt.Slow); OvStep(L.T("cleaning") + " " + L.T("t_" + tt.Key) + (tt.Slow ? "  ·  " + L.T("slow_note") : "")); });
                    CleanResult r;
                    try { r = c.Clean(t); }
                    catch (Exception ex) { r = new CleanResult { Key = t.Key, State = ItemState.Skipped }; r.Notes.Add(Cleaner.Friendly(ex)); }
                    if (t.Key == "browser" && browserOpen) r.Notes.Add("note_browser");
                    results.Add(r);
                    int k = ++i;
                    var rr = r;
                    long soFar = results.Sum(x => x.Freed);
                    Ui(() =>
                    {
                        string detail = tt.IsDns ? L.T("refreshed") : string.Format(L.T("freed_x"), Fmt.Size(rr.Freed));
                        if (rr.State == ItemState.Skipped) detail = L.T("skipped");
                        SetOvItem(tt.Key, rr.State, detail);
                        OvProgress(k * 100.0 / total);
                        TB("EngFound").Text = Fmt.Size(soFar);
                        SetTargetSize(tt);
                        string line = "  " + L.T("t_" + tt.Key) + ": " + detail;
                        if (rr.Locked > 0) line += "  (" + string.Format(L.T("note_locked"), rr.Locked) + ")";
                        if (rr.Scheduled > 0) line += "  (" + string.Format(L.T("note_restart"), rr.Scheduled) + ")";
                        Log(line);
                    });
                }
                if (trim)
                {
                    if (cancelFlag) Ui(() => SetOvItem("ram", ItemState.Skipped, L.T("stopped")));
                    else
                    {
                        Ui(() => { SetOvItem("ram", ItemState.Working, L.T("freeing")); OvStep(L.T("freeing")); });
                        try
                        {
                            ram = Memory.Trim(p => Ui(() => OvProgress((i + p) * 100.0 / total)));
                            var g = ram;
                            Ui(() => SetOvItem("ram", ItemState.Done, string.Format(L.T("released_x"), Fmt.Size(g))));
                        }
                        catch (Exception ex) { Ui(() => SetOvItem("ram", ItemState.Skipped, L.T("skipped"))); global::Kemas.Log.Error("Trim", ex); }
                    }
                    Ui(() => OvProgress(100));
                }
            }, () =>
            {
                activeCleaner = null;
                long freed = results.Sum(r => r.Freed);
                int cleaned = results.Count(r => r.State != ItemState.Skipped);
                int skipped = results.Count(r => r.State == ItemState.Skipped);
                var notes = new List<Tuple<string, bool>>();
                foreach (var r in results)
                {
                    string name = L.T("t_" + r.Key);
                    var parts = r.Notes.Select(NoteText).ToList();
                    if (r.Locked > 0) parts.Insert(0, string.Format(L.T("note_locked"), r.Locked));
                    if (r.Scheduled > 0) parts.Insert(0, string.Format(L.T("note_restart"), r.Scheduled));
                    if (parts.Count == 0) continue;
                    bool warn = r.State != ItemState.Done;
                    string head = r.State == ItemState.Skipped ? L.T("was_skipped") : r.State == ItemState.Partial ? L.T("partly") : "";
                    notes.Add(Tuple.Create(name + (head.Length > 0 ? " " + head : "") + ": " + string.Join("; ", parts), warn));
                }
                if (cancelFlag) notes.Add(Tuple.Create(L.T("you_stopped"), false));
                var chips = new List<Tuple<string, string>> { Tuple.Create(string.Format(L.T("chip_cleaned"), cleaned), "good") };
                if (skipped > 0) chips.Add(Tuple.Create(string.Format(L.T("chip_skipped"), skipped), "warn"));
                if (ram >= 0) chips.Add(Tuple.Create("RAM +" + Fmt.Size(ram), "cyan"));
                chips.Add(Tuple.Create(watch.Elapsed.TotalSeconds.ToString("0.0") + "s", "plain"));
                string title = L.T("done_title");
                if (cleaned == 0 && skipped > 0) title = L.T("done_none");
                else if (skipped > 0 || notes.Any(n => n.Item2)) title = L.T("done_skips");
                engDetails.Clear();
                foreach (var r in results) engDetails.Add(Tuple.Create(L.T("t_" + r.Key), r.State == ItemState.Skipped ? L.T("skipped") : Fmt.Size(r.Freed), r.State == ItemState.Skipped ? "skip" : r.Freed > 0 ? "ok" : "zero"));
                TB("EngFound").Text = Fmt.Size(freed);
                engAgain = () => StartScan(true);
                ShowDone(title, L.T("done_sub"), freed, false, Tx("Space cleaned", "Ruang dibersihkan"), chips, notes);
                junkTotal = targets.Sum(t => t.Size);
                TB("JunkText").Text = Fmt.Size(junkTotal);
                TB("JunkSub").Text = L.T("left_in_use");
                S.LastClean = DateTime.Now.ToString("dd MMM, HH:mm", L.Culture);
                S.LastFreed = freed; S.TotalFreed += freed; S.CleanCount++;
                SaveNow();
                UpdateLastClean();
                UpdateSelectedTotal();
                Log(string.Format(L.T("clean_done"), Fmt.Size(freed)));
                var rc = new System.Text.StringBuilder();
                foreach (var r in results) rc.AppendLine(L.T("t_" + r.Key) + ": " + (r.State == ItemState.Skipped ? L.T("hist_skipped") : Fmt.Size(r.Freed)) + (r.Locked > 0 ? "  (" + string.Format(L.T("note_locked"), r.Locked) + ")" : ""));
                History.Add("clean", L.T("smart"), string.Format(L.T("hist_freed"), Fmt.Size(freed)) + (skipped > 0 ? "  ·  " + string.Format(L.T("chip_skipped"), skipped) : ""), rc.ToString());
                RefreshHistory();
            }, err =>
            {
                activeCleaner = null;
                // Unexpected errors are not a successful cleanup. Stop the
                // overlay immediately before permitting another operation.
                OvUntrack();
                StopScene();
                var overlay = E<Grid>("Overlay");
                overlay.BeginAnimation(UIElement.OpacityProperty, null);
                overlay.Visibility = Visibility.Collapsed;
                engMode = "op"; engAgain = null; engFinish = null;
                Toast(Tx("Cleaning did not finish. Some changes may have occurred; scan again.",
                    "Pembersihan tidak selesai. Sebahagian perubahan mungkin berlaku; imbas semula."), "E916");
            });
        }

        string NoteText(string key)
        {
            if (key == null) return "";
            if (key.StartsWith("err_") || key.StartsWith("note_")) return L.T(key);
            return key;
        }

        // ================================================================ overlay
        readonly Dictionary<string, Tuple<TextBlock, TextBlock>> ovRows = new Dictionary<string, Tuple<TextBlock, TextBlock>>();
        readonly Dictionary<string, Tuple<Border, string, Border>> ovMeta = new Dictionary<string, Tuple<Border, string, Border>>();   // card, name, status pill

        /// One card per category: tile, name, status pill, and the result once known. All cards share one size.
        void ShowOverlay(string title, string sub, List<Tuple<string, string>> items)
        {
            TB("OvTitle").Text = title; TB("OvSub").Text = sub;
            var list = E<UniformGrid>("OvList");
            list.Children.Clear(); ovRows.Clear(); ovMeta.Clear();
            list.Columns = items.Count <= 2 ? 1 : 2;
            foreach (var it in items)
            {
                var card = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 12, 12, 12), Margin = new Thickness(0, 0, 8, 8), MinHeight = 76,
                    Background = new SolidColorBrush(Ink(0x0C)), BorderBrush = new SolidColorBrush(Ink(0x14)), BorderThickness = new Thickness(1) };
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Border tbg; TextBlock tic;
                var tile = NavTile(ItemGlyph(it.Item1), "#4A93FF", 36, 15, out tbg, out tic); tile.VerticalAlignment = VerticalAlignment.Top;
                tic.Foreground = new SolidColorBrush(Col("#9FD8FF"));
                g.Children.Add(tile);
                var mid = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                var nm = new TextBlock { Text = it.Item2, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
                nm.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                var dt = new TextBlock { Text = L.T("waiting"), FontSize = 12.5, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
                dt.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                mid.Children.Add(nm); mid.Children.Add(dt);
                Grid.SetColumn(mid, 1); g.Children.Add(mid);
                var pill = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), VerticalAlignment = VerticalAlignment.Top, Background = new SolidColorBrush(Ink(0x10)) };
                var ic = new TextBlock { Text = "○", FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform() };
                ic.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                pill.Child = ic;
                Grid.SetColumn(pill, 2); g.Children.Add(pill);
                card.Child = g;
                list.Children.Add(card);
                ovRows[it.Item1] = Tuple.Create(ic, dt);
                ovMeta[it.Item1] = Tuple.Create(card, it.Item2, pill);
            }
            BT("BtnStop").Visibility = Visibility.Visible;
            E<Grid>("WorkView").Visibility = Visibility.Visible;
            E<Grid>("DoneView").Visibility = Visibility.Collapsed;
            BT("BtnStop").IsEnabled = true; BT("BtnStop").Content = L.T("stop");
            OvProgress(0);
            var ov = E<Grid>("Overlay");
            PlaceOverlay();
            ov.Visibility = Visibility.Visible;
            ov.BeginAnimation(UIElement.OpacityProperty, Anim(0, 1, 320));
            var sc = (ScaleTransform)E<Border>("OverlayCard").RenderTransform;
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(0.97, 1, 380));
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(0.97, 1, 380));
            StartScene();
            EngBegin(items.Count);
            OvStep(engMode == "scan" ? Tx("Preparing system analysis...", "Menyediakan analisis sistem...") : L.T("starting"));
            BT("BtnStop").Focus();
        }

        /// The sheet covers the content area only: the sidebar, title bar and status bar stay visible.
        void PlaceOverlay()
        {
            var side = E<FrameworkElement>("SideBar");
            E<Grid>("Overlay").Margin = new Thickness(side.Visibility == Visibility.Visible ? side.ActualWidth : 0, 64, 0, 40);
        }

        void OvProgress(double p)
        {
            E<ProgressBar>("OvBar").Value = p;
            TB("OvPct").Text = p.ToString("0") + "%";
            E<ProgressBar>("MainProgress").Value = p;
        }
        // A step with no measurable progress shows its running time and a light sweep; the percentage only moves when a step really finishes.
        DispatcherTimer ovTimer; string ovKey; DateTime ovStart;
        void OvTrack(string key, double baseP, double span, bool slow)
        {
            ovKey = key; ovStart = DateTime.UtcNow;
            if (ovTimer == null) { ovTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; ovTimer.Tick += OvTick; }
            ovTimer.Start();
            Shimmer(true);
        }
        void OvUntrack() { ovKey = null; if (ovTimer != null) ovTimer.Stop(); Shimmer(false); }
        void OvTick(object s, EventArgs e)
        {
            if (ovKey == null) return;
            var el = DateTime.UtcNow - ovStart;
            Tuple<TextBlock, TextBlock> r;
            if (ovRows.TryGetValue(ovKey, out r)) r.Item2.Text = L.T("cleaning") + " " + ((int)el.TotalMinutes) + ":" + el.Seconds.ToString("00");
        }
        void OvStep(string s) { TB("OvStep").Text = s; TB("StatusText").Text = s; }

        void SetOvItem(string key, ItemState state, string detail)
        {
            Tuple<TextBlock, TextBlock> r; Tuple<Border, string, Border> meta;
            if (!ovRows.TryGetValue(key, out r) || !ovMeta.TryGetValue(key, out meta)) return;
            var ic = r.Item1;
            var rot = (RotateTransform)ic.RenderTransform;
            rot.BeginAnimation(RotateTransform.AngleProperty, null);
            if (state != ItemState.Working && key == ovKey) OvUntrack();
            ic.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
            var card = meta.Item1; var pill = meta.Item3;
            string hex = state == ItemState.Working ? "#24C8F4" : state == ItemState.Done ? "#22B573" : state == ItemState.Partial ? "#F3A83B" : "#E85D6A";
            var c = (Color)ColorConverter.ConvertFromString(hex);
            card.BorderBrush = new SolidColorBrush(state == ItemState.Working ? Color.FromArgb(0x77, c.R, c.G, c.B) : Ink(0x14));
            card.Background = new SolidColorBrush(state == ItemState.Working ? Color.FromArgb(0x1A, c.R, c.G, c.B) : Ink(0x0C));
            pill.Background = new SolidColorBrush(Color.FromArgb(0x26, c.R, c.G, c.B));
            ic.Foreground = new SolidColorBrush(c);
            switch (state)
            {
                case ItemState.Working:
                    if (engStage == "init") EngStage(engMode == "scan" ? "scan" : engMode == "clean" ? "clean" : "op");
                    ic.Text = Glyph("E895");
                    if (!S.ReducedMotion) rot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever });
                    r.Item2.Foreground = new SolidColorBrush(c); break;
                case ItemState.Done: ic.Text = Glyph("E73E"); r.Item2.Foreground = Hex("#C8D4EE"); break;
                case ItemState.Partial: ic.Text = Glyph("E7BA"); r.Item2.Foreground = new SolidColorBrush(c); break;
                case ItemState.Skipped: ic.Text = Glyph("E711"); r.Item2.Foreground = new SolidColorBrush(c); break;
            }
            if (state != ItemState.Working)
            {
                if (!S.ReducedMotion) { pill.BeginAnimation(UIElement.OpacityProperty, Anim(0.2, 1, 260)); card.BeginAnimation(UIElement.OpacityProperty, Anim(0.75, 1, 300)); }
                Activity(meta.Item2 + ": " + detail, state == ItemState.Done ? "good" : state == ItemState.Partial ? "warn" : "bad");
                if (engMode != "scan") EngCount(Math.Min(engTotal, engDone + 1), null);
                if (engMode == "op") { engIssues += state == ItemState.Done ? 0 : 1; TB("EngFound").Text = engIssues.ToString(); }
            }
            r.Item2.Text = detail;
        }

        double countTarget; bool countFiles; DateTime countStart;
        void ShowDone(string title, string sub, double value, bool files, string bigSub, List<Tuple<string, string>> chips, List<Tuple<string, bool>> notes, string outcome = null)
        {
            OvUntrack();
            if (outcome == null) outcome = cancelFlag ? "cancel" : notes.Any(n => n.Item2) || chips.Any(c => c.Item2 == "warn") ? "partial" : "done";
            E<Grid>("WorkView").Visibility = Visibility.Collapsed;
            BT("BtnStop").Visibility = Visibility.Collapsed;
            var dv = E<Grid>("DoneView");
            dv.Visibility = Visibility.Visible;
            dv.BeginAnimation(UIElement.OpacityProperty, Anim(0, 1, 380));
            TB("DoneTitle").Text = title; TB("DoneSub").Text = sub; TB("DoneBigSub").Text = bigSub;
            OvStep(outcome == "done" ? (engMode == "scan" ? Tx("System analysis completed.", "Analisis sistem selesai.") : Tx("All steps completed.", "Semua langkah selesai."))
                 : outcome == "cancel" ? Tx("Stopped. Results so far are kept.", "Dihentikan. Hasil setakat ini disimpan.")
                 : outcome == "error" ? Tx("The operation did not finish.", "Operasi tidak selesai.")
                 : Tx("Finished with some items skipped.", "Selesai dengan beberapa item dilangkau."));
            var wrap = E<WrapPanel>("DoneChips"); wrap.Children.Clear();
            foreach (var c in chips)
            {
                string fg = c.Item2 == "good" ? "#21C98A" : c.Item2 == "warn" ? "#F5A524" : c.Item2 == "cyan" ? "#22C4F0" : null;
                var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(11, 5, 11, 5), Margin = new Thickness(0, 0, 8, 6) };
                var t = new TextBlock { Text = c.Item1, FontSize = 14 };
                if (fg != null) { t.Foreground = Hex(fg); b.Background = Hex("#26" + fg.Substring(1)); }
                else { t.Foreground = Hex("#C8D4EE"); b.Background = new SolidColorBrush(Ink(0x14)); }
                b.Child = t; wrap.Children.Add(b);
            }
            var np = E<StackPanel>("DoneNotes"); np.Children.Clear();
            if (notes.Count == 0) notes.Add(Tuple.Create(L.T("all_good"), false));
            foreach (var n in notes)
            {
                var g = new Grid { Margin = new Thickness(0, 0, 0, 7) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                var ic = new TextBlock { Text = Glyph(n.Item2 ? "E7BA" : "E946"), FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13.5, Margin = new Thickness(0, 2, 0, 0),
                    Foreground = (Brush)W.FindResource(n.Item2 ? "WarnBrush" : "CyanBrush") };
                var tx = new TextBlock { Text = n.Item1, TextWrapping = TextWrapping.Wrap, FontSize = 14, Foreground = Hex("#B5C3E0") };
                Grid.SetColumn(tx, 1); g.Children.Add(ic); g.Children.Add(tx); np.Children.Add(g);
            }
            EngResult(outcome);
            if (outcome == "done")
            {
                E<Ellipse>("DoneCircle").BeginAnimation(Shape.StrokeDashOffsetProperty, Anim(51, 0, 600));
                var a2 = Anim(9, 0, 380); a2.BeginTime = TimeSpan.FromMilliseconds(450);
                E<System.Windows.Shapes.Path>("DoneCheck").BeginAnimation(Shape.StrokeDashOffsetProperty, a2);
            }
            countTarget = value; countFiles = files; countStart = DateTime.UtcNow;
            CompositionTarget.Rendering -= CountFrame; CompositionTarget.Rendering += CountFrame;
        }

        void CountFrame(object s, EventArgs e)
        {
            double p = Math.Min(1, (DateTime.UtcNow - countStart).TotalMilliseconds / 1100);
            double v = countTarget * (1 - Math.Pow(1 - p, 3));
            TB("DoneBig").Text = countFiles ? v.ToString("N0") : Fmt.Size(v);
            if (p >= 1) CompositionTarget.Rendering -= CountFrame;
        }

        void HideOverlay()
        {
            OvUntrack();
            var ov = E<Grid>("Overlay");
            var a = Anim(1, 0, 220);
            a.Completed += (s, e) => { StopScene(); ov.Visibility = Visibility.Collapsed; UpdateStats(); if (currentPage == "PageRam") LoadRam(); Native.TrimSelf(); };
            ov.BeginAnimation(UIElement.OpacityProperty, a);
            engMode = "op"; engAgain = null; engFinish = null;
        }

        /// Removes the video that older versions downloaded; KEMAS no longer fetches anything for its animation.
        // Beta badge + live countdown to the official public release (25 Oct 2026, 00:00 Malaysia time).
        void StartBetaCountdown()
        {
            var target = new DateTimeOffset(2026, 10, 25, 0, 0, 0, TimeSpan.FromHours(8));
            var tb = E<TextBlock>("BetaCountdown"); var pill = E<FrameworkElement>("BetaPill");
            Action tick = null;
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            tick = () =>
            {
                var left = target - DateTimeOffset.Now;
                if (left <= TimeSpan.Zero) { tb.Text = "Official release"; t.Stop(); return; }
                tb.Text = string.Format("{0}d {1:00}:{2:00}:{3:00}", left.Days, left.Hours, left.Minutes, left.Seconds);
            };
            t.Tick += (s, a) => tick(); tick(); t.Start();
        }

        void RemoveLegacyAnimation()
        {
            try { var f = System.IO.Path.Combine(AppInfo.DataDir, "kemas_anim.mp4"); if (File.Exists(f)) File.Delete(f); } catch { }
        }

        // ================================================================ dialog
        Action dialogYes;
        void Ask(string title, string msg, string yes, string icon, bool danger, Action onYes, string checkText = null)
        {
            TB("DialogTitle").Text = title;
            TB("DialogMsg").Text = msg;
            BT("BtnDialogYes").Content = yes;
            BT("BtnDialogNo").Visibility = onYes == null ? Visibility.Collapsed : Visibility.Visible;
            TB("DialogIcon").Text = Glyph(icon);
            E<Border>("DialogBadge").Background = danger ? (Brush)W.FindResource("BadBrush") : (Brush)W.FindResource("AccentGrad");
            var cb = E<CheckBox>("DialogCheck");
            cb.Visibility = checkText == null ? Visibility.Collapsed : Visibility.Visible;
            cb.Content = checkText; cb.IsChecked = false;
            dialogYes = onYes;
            var layer = E<Grid>("DialogLayer");
            layer.Visibility = Visibility.Visible;
            layer.BeginAnimation(UIElement.OpacityProperty, Anim(0, 1, 160));
            var sc = (ScaleTransform)E<Border>("DialogCard").RenderTransform;
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(0.92, 1, 260, new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut }));
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(0.92, 1, 260, new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut }));
            BT("BtnDialogYes").Focus();
        }
        bool DialogChecked { get { return E<CheckBox>("DialogCheck").IsChecked == true; } }

        void CloseDialog(bool yes)
        {
            var act = dialogYes; dialogYes = null;
            var checkedState = DialogChecked;
            E<Grid>("DialogLayer").Visibility = Visibility.Collapsed;
            if (yes && act != null) { lastDialogChecked = checkedState; act(); }
        }
        bool lastDialogChecked;

        // ================================================================ organizer
        void BuildOrganizer()
        {
            folders = new ObservableCollection<FolderVM>(S.OrgFolders.Select(f => new FolderVM(f)));
            rules = new ObservableCollection<RuleVM>(S.OrgRules.Select(r => new RuleVM(r)));
            E<ItemsControl>("OrgFolderList").ItemsSource = folders;
            E<ItemsControl>("OrgRuleList").ItemsSource = rules;
            loadingUi = true;
            E<TextBox>("OthersName").Text = S.OrgOthersName;
            loadingUi = false;
            plan = null;
        }

        void OnTemplateClick(object sender, RoutedEventArgs e)
        {
            var fe = e.OriginalSource as FrameworkElement;
            if (fe == null) return;
            string tag = fe.Tag as string;
            if (tag == "removefolder")
            {
                var vm = fe.DataContext as FolderVM;
                if (vm == null) return;
                folders.Remove(vm); S.OrgFolders.Remove(vm.M); plan = null; QueueSave();
            }
            else if (tag == "removerule")
            {
                var vm = fe.DataContext as RuleVM;
                if (vm == null) return;
                rules.Remove(vm); S.OrgRules.Remove(vm.M); plan = null; QueueSave();
            }
            else if (tag == "startup")
            {
                var item = fe.DataContext as StartupItem;
                var cb = fe as CheckBox;
                if (item == null || cb == null) return;
                if (item.StoreAdminLocked) { cb.IsChecked = item.Enabled; ShowStoreAdminInfo(); return; }
                bool want = !item.Enabled;
                try
                {
                    Startup.SetEnabled(item, want); Toast(string.Format(want ? L.T("startup_enabled") : L.T("startup_disabled"), item.Name), "E73E");
                    History.Add("startup", L.T("hist_startup"), string.Format(want ? L.T("startup_enabled") : L.T("startup_disabled"), item.Name), "", "startup:" + item.Name + "|" + (!want ? "1" : "0"));
                    RefreshHistory();
                }
                catch (Exception ex) { Toast(L.T("startup_fail_item"), "E7BA"); global::Kemas.Log.Error("Startup", ex); }
                cb.IsChecked = item.Enabled;
                UpdateStartupSummary();
            }
            else if (tag == "changed") { plan = null; }
        }

        void AddFolder()
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = L.T("pick_folder"), ShowNewFolderButton = false })
            {
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                string p = dlg.SelectedPath;
                if (S.OrgFolders.Any(x => string.Equals(x.Path, p, StringComparison.OrdinalIgnoreCase))) { Toast(L.T("folder_exists"), "E7BA"); return; }
                string root = System.IO.Path.GetPathRoot(p);
                if (string.Equals(root, p, StringComparison.OrdinalIgnoreCase) || p.StartsWith(Cleaner.Win, StringComparison.OrdinalIgnoreCase)
                    || p.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase))
                { Toast(L.T("folder_unsafe"), "E7BA"); return; }
                var f = new OrgFolder(new DirectoryInfo(p).Name, p, true, false);
                S.OrgFolders.Add(f); folders.Add(new FolderVM(f)); plan = null; QueueSave();
            }
        }

        void ExportRules()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { FileName = "KEMAS-organizer-rules.json", Filter = "KEMAS rules (*.json)|*.json", DefaultExt = ".json" };
            if (dlg.ShowDialog(W) != true) return;
            try
            {
                var prof = new OrgProfile { Rules = S.OrgRules, OthersName = S.OrgOthersName, DateFormat = S.OrgDateFormat };
                File.WriteAllText(dlg.FileName, Json.Write(prof), System.Text.Encoding.UTF8);
                Toast(L.T("exported"), "E73E");
            }
            catch (Exception ex) { Toast(L.T("export_fail") + " " + ex.Message, "E7BA"); }
        }

        void ImportRules()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "KEMAS rules (*.json)|*.json|All files|*.*" };
            if (dlg.ShowDialog(W) != true) return;
            try
            {
                var prof = Json.Read<OrgProfile>(File.ReadAllText(dlg.FileName, System.Text.Encoding.UTF8));
                if (prof == null || prof.Rules == null || prof.Rules.Count == 0) throw new InvalidDataException(L.T("import_invalid"));
                S.OrgRules = prof.Rules.Where(r => r != null && !string.IsNullOrWhiteSpace(r.Name)).Take(200).ToList();
                if (!string.IsNullOrWhiteSpace(prof.OthersName)) S.OrgOthersName = prof.OthersName;
                S.OrgDateFormat = Math.Max(0, Math.Min(2, prof.DateFormat));
                BuildOrganizer(); LoadSettingsIntoUi(); QueueSave();
                Toast(string.Format(L.T("imported"), S.OrgRules.Count), "E73E");
            }
            catch (Exception ex) { Toast(L.T("import_fail") + " " + ex.Message, "E7BA"); }
        }

        void StartPreview(Action then)
        {
            if (busy) { Toast(L.T("please_wait"), "E916"); return; }
            E<RadioButton>("OrgTabPreview").IsChecked = true;
            TB("OrgSummary").Text = L.T("looking");
            var fl = S.OrgFolders.ToList(); var rl = S.OrgRules.ToList(); string others = S.OrgOthersName; int fmt = S.OrgDateFormat;
            List<PlanItem> result = null;
            Run(() => { result = Organizer.Plan(fl, rl, others, fmt); }, () =>
            {
                plan = result ?? new List<PlanItem>();
                E<DataGrid>("OrgGrid").ItemsSource = plan;
                if (plan.Count == 0) { TB("OrgSummary").Text = L.T("already_tidy"); Log(L.T("already_tidy")); return; }
                var parts = plan.GroupBy(p => p.Folder).Select(g => string.Format(L.T("n_in"), g.Count(), g.Key));
                TB("OrgSummary").Text = string.Format(L.T("will_move"), plan.Count) + "  " + string.Join("  |  ", parts);
                Log(string.Format(L.T("preview_ready"), plan.Count));
                if (then != null) then();
            });
        }

        void RequestOrganize()
        {
            Action ask = () => Ask(L.T("org_q"), string.Format(L.T("org_q_d"), plan.Count), L.T("organize"), "E8B7", false, StartOrganize);
            if (plan == null) StartPreview(() => { if (plan.Count > 0) ask(); }); else if (plan.Count > 0) ask(); else Toast(L.T("already_tidy"), "E73E");
        }

        void StartOrganize()
        {
            var p = plan.ToList();
            var groups = p.GroupBy(x => x.Folder).ToList();
            OrgOutcome res = null;
            var watch = Stopwatch.StartNew();
            RunMaintenance(() =>
            {
                ShowOverlay(L.T("ov_org"), L.T("ov_org_d"), groups.Select(g => Tuple.Create("org_" + g.Key, string.Format(L.T("n_files"), g.Key, g.Count()))).ToList());
            }, () =>
            {
                string lastFolder = null;
                res = Organizer.Run(p, () => cancelFlag, (i, n, item) =>
                {
                    if (item.Folder != lastFolder)
                    {
                        string prev = lastFolder; lastFolder = item.Folder;
                        Ui(() => { if (prev != null) SetOvItem("org_" + prev, ItemState.Done, L.T("done_word")); SetOvItem("org_" + item.Folder, ItemState.Working, L.T("moving")); });
                    }
                    if (i % 3 == 0 || i == n) Ui(() => { OvProgress(i * 100.0 / n); OvStep(L.T("moving") + " " + item.File); });
                });
                if (lastFolder != null) { var lf = lastFolder; Ui(() => SetOvItem("org_" + lf, ItemState.Done, L.T("done_word"))); }
            }, () =>
            {
                if (res == null)
                {
                    ShowDone(L.T("org_failed"), L.T("err_undo_record"), 0, true, L.T("files_tidied"),
                        new List<Tuple<string, string>>(), new List<Tuple<string, bool>> { Tuple.Create(L.T("err_undo_record"), true) }, "error");
                    RefreshHistory();
                    return;
                }
                foreach (var g in groups)
                {
                    int bad = res.Skipped.Count(s => g.Any(x => s.StartsWith(x.File + "|")));
                    if (bad > 0) SetOvItem("org_" + g.Key, ItemState.Partial, string.Format(L.T("x_skipped"), bad));
                }
                var notes = res.Skipped.Take(25).Select(s => { var a = s.Split('|'); return Tuple.Create(a[0] + ": " + NoteText(a.Length > 1 ? a[1] : ""), true); }).ToList();
                if (res.Skipped.Count > 25) notes.Add(Tuple.Create(string.Format(L.T("more_skipped"), res.Skipped.Count - 25), true));
                if (cancelFlag) notes.Add(Tuple.Create(L.T("you_stopped"), false));
                if (res.Moved > 0) notes.Add(Tuple.Create(L.T("undo_hint"), false));
                var chips = new List<Tuple<string, string>> { Tuple.Create(string.Format(L.T("chip_moved"), res.Moved), "good") };
                if (res.Skipped.Count > 0) chips.Add(Tuple.Create(string.Format(L.T("chip_skipped"), res.Skipped.Count), "warn"));
                chips.Add(Tuple.Create(watch.Elapsed.TotalSeconds.ToString("0.0") + "s", "plain"));
                ShowDone(res.Skipped.Count > 0 ? L.T("org_done_skips") : L.T("org_done"), L.T("org_done_sub"), res.Moved, true, L.T("files_tidied"), chips, notes);
                plan = null; E<DataGrid>("OrgGrid").ItemsSource = null;
                TB("OrgSummary").Text = string.Format(L.T("organized_n"), res.Moved);
                Log(string.Format(L.T("organized_n"), res.Moved));
                if (res.Moved > 0) { History.Add("organize", L.T("hist_org"), string.Format(L.T("organized_n"), res.Moved), "", string.IsNullOrEmpty(res.UndoFile) ? "" : "org:" + res.UndoFile); RefreshHistory(); }
            }, err => AbortOrganizerMaintenance(false));
        }

        void RequestUndo()
        {
            if (busy) { Toast(L.T("please_wait"), "E916"); return; }
            var f = Organizer.LastUndoFile();
            if (f == null) { Ask(L.T("nothing_undo"), L.T("nothing_undo_d"), "OK", "E946", false, null); return; }
            int n = Organizer.UndoCount(f);
            Ask(L.T("undo_q"), string.Format(L.T("undo_q_d"), n), L.T("undo"), "E7A7", false, () =>
            {
                OrgOutcome res = null;
                RunMaintenance(() =>
                {
                    ShowOverlay(L.T("ov_undo"), L.T("ov_undo_d"), new List<Tuple<string, string>> { Tuple.Create("undo", L.T("restore_item")) });
                }, () =>
                {
                    Ui(() => SetOvItem("undo", ItemState.Working, L.T("restoring")));
                    res = Organizer.Undo(f, (i, total) => { if (i % 3 == 0 || i == total) Ui(() => OvProgress(i * 100.0 / total)); });
                }, () =>
                {
                    if (res == null)
                    {
                        SetOvItem("undo", ItemState.Skipped, L.T("undo_retry_body"));
                        ShowDone(L.T("undo_incomplete"), L.T("undo_retry_body"), 0, true, L.T("files_restored"),
                            new List<Tuple<string, string>>(), new List<Tuple<string, bool>> { Tuple.Create(L.T("undo_retry_body"), true) }, "error");
                        RefreshHistory();
                        return;
                    }
                    bool pending = res.UndoFile != null || res.Skipped.Count > 0;
                    SetOvItem("undo", pending ? ItemState.Partial : ItemState.Done, string.Format(L.T("restored_n"), res.Moved));
                    var notes = res.Skipped.Take(25).Select(s => { var a = s.Split('|'); return Tuple.Create(a[0] + ": " + NoteText(a.Length > 1 ? a[1] : ""), true); }).ToList();
                    var chips = new List<Tuple<string, string>> { Tuple.Create(string.Format(L.T("chip_restored"), res.Moved), "good") };
                    if (res.Skipped.Count > 0) chips.Add(Tuple.Create(string.Format(L.T("chip_skipped"), res.Skipped.Count), "warn"));
                    ShowDone(L.T(pending ? "undo_incomplete" : "undo_done"), L.T(pending ? "undo_retry_body" : "undo_done_sub"), res.Moved, true, L.T("files_restored"), chips, notes, pending ? "partial" : "done");
                    Log(string.Format(L.T("restored_n"), res.Moved));
                    if (!pending) History.MarkUndone("org:" + f);
                    History.Add("undo", L.T("hist_undo_org"), string.Format(L.T("restored_n"), res.Moved));
                    RefreshHistory();
                }, err => AbortOrganizerMaintenance(true));
            });
        }

        // An unexpected error may occur after a move or journal write. Never report
        // zero changes or success in that case; require a fresh preview or recovery check.
        void AbortOrganizerMaintenance(bool undo)
        {
            OvUntrack();
            StopScene();
            var overlay = E<Grid>("Overlay");
            overlay.BeginAnimation(UIElement.OpacityProperty, null);
            overlay.Visibility = Visibility.Collapsed;
            engMode = "op"; engAgain = null; engFinish = null;
            if (!undo)
            {
                plan = null;
                E<DataGrid>("OrgGrid").ItemsSource = null;
                TB("OrgSummary").Text = L.T("org_failed");
            }
            Toast(undo
                ? Tx("Undo did not finish. Some files may have been restored; check Recovery before retrying.",
                    "Buat asal tidak selesai. Sesetengah fail mungkin telah dipulihkan; semak Pemulihan sebelum mencuba lagi.")
                : Tx("Organizing did not finish. Some files may have moved; preview again and check Recovery.",
                    "Pengurusan fail tidak selesai. Sesetengah fail mungkin telah dipindahkan; pratonton semula dan semak Pemulihan."), "E916");
            RefreshHistory();
        }

        // ================================================================ memory
        void LoadRam()
        {
            List<ProcRow> rows = null;
            Bg("memory", () => { rows = Memory.Groups(); }, () =>
            {
                foreach (var r in rows) r.Status = r.Protected ? L.T("st_protected") : L.T("st_canclose");
                E<DataGrid>("ProcGrid").ItemsSource = rows;
                UpdateStats();
            });
        }

        void StartTrim()
        {
            ShowOverlay(L.T("ov_ram"), L.T("ov_ram_d"), new List<Tuple<string, string>> { Tuple.Create("ram", L.T("free_ram_item")) });
            long gain = 0;
            var watch = Stopwatch.StartNew();
            Run(() =>
            {
                Ui(() => SetOvItem("ram", ItemState.Working, L.T("freeing")));
                gain = Memory.Trim(p => Ui(() => OvProgress(p * 100)));
            }, () =>
            {
                OvProgress(100);
                SetOvItem("ram", ItemState.Done, string.Format(L.T("released_x"), Fmt.Size(gain)));
                ShowDone(L.T("ram_done"), L.T("ram_done_sub"), gain, false, L.T("ram_released"),
                    new List<Tuple<string, string>> { Tuple.Create(watch.Elapsed.TotalSeconds.ToString("0.0") + "s", "plain") },
                    new List<Tuple<string, bool>> { Tuple.Create(L.T("ram_note"), false) });
                Log(string.Format(L.T("released_x"), Fmt.Size(gain)));
            });
        }

        void RequestKill()
        {
            var sel = E<DataGrid>("ProcGrid").SelectedItems.Cast<ProcRow>().ToList();
            if (sel.Count == 0) { Toast(L.T("select_app"), "E7BA"); return; }
            var ok = sel.Where(r => !r.Protected).ToList();
            if (ok.Count == 0) { Ask(L.T("protected_q"), L.T("protected_d"), "OK", "E72E", false, null); return; }
            string names = string.Join(", ", ok.Select(r => r.App + " (" + r.RAM + ")"));
            string msg = string.Format(L.T("kill_d"), names);
            if (ok.Count < sel.Count) msg += "\n\n" + L.T("kill_protected");
            Ask(L.T("kill_q"), msg, L.T("end_apps"), "E7BA", true, () =>
            {
                foreach (var r in ok)
                {
                    int n = Memory.Kill(r.App);
                    Log(n > 0 ? string.Format(L.T("ended"), r.App, r.RAM) : string.Format(L.T("end_fail"), r.App));
                }
                Delay(500, LoadRam);
            });
        }

        // ================================================================ startup apps
        List<StartupItem> startupItems;
        void LoadStartup()
        {
            List<StartupItem> items = null;
            Bg("startup", () => { items = Startup.List(); foreach (var it in items) it.Tag = StartupImpact.Level(it); }, () =>
            {
                foreach (var it in items)
                {
                    var c = it.Tag == 3 ? Color.FromRgb(0xED, 0x62, 0x6B) : it.Tag == 2 ? Color.FromRgb(0xE0, 0x96, 0x1F) : Color.FromRgb(0x27, 0xB7, 0x7A);
                    it.ImpactText = L.T(it.Tag == 3 ? "impact_high" : it.Tag == 2 ? "impact_med" : "impact_low");
                    it.ImpactBrush = new SolidColorBrush(c); it.ImpactBg = new SolidColorBrush(Color.FromArgb(0x24, c.R, c.G, c.B));
                }
                startupItems = items;
                startupLoaded = true;
                E<ItemsControl>("StartupList").ItemsSource = items;
                var startupLock = E<ContentControl>("StartupStoreLock");
                startupLock.Content = items.Any(it => it.StoreAdminLocked) ? StoreLockCard() : null;
                UpdateStartupSummary();
            });
        }

        void UpdateStartupSummary()
        {
            if (startupItems == null) return;
            TB("StartupSummary").Text = string.Format(L.T("startup_summary"), startupItems.Count(i => i.Enabled), startupItems.Count);
        }

        // ================================================================ programs
        void LoadApps()
        {
            List<AppRow> rows = null;
            Bg("apps", () => { rows = Programs.List(); }, () =>
            {
                allApps = rows; appsLoaded = true;
                FilterApps();
                TB("AppSummary").Text = string.Format(L.T("apps_summary"), rows.Count, Fmt.Size(rows.Sum(a => a.SizeMB) * 1048576));
            });
        }

        void FilterApps()
        {
            if (allApps == null) return;
            string q = E<TextBox>("AppSearch").Text.Trim();
            E<DataGrid>("AppGrid").ItemsSource = q.Length == 0 ? allApps
                : allApps.Where(a => a.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (a.Publisher ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        void RequestUninstallApp()
        {
            var a = E<DataGrid>("AppGrid").SelectedItem as AppRow;
            if (a == null) { Toast(L.T("select_program"), "E7BA"); return; }
            Ask(string.Format(L.T("uninstall_q"), a.Name), L.T("uninstall_d"), L.T("uninstall"), "E74D", true, () =>
            {
                try { Programs.StartUninstall(a); Log(string.Format(L.T("uninstall_started"), a.Name)); }
                catch (Exception ex) { Toast(L.T("uninstall_fail") + " " + ex.Message, "E7BA"); }
            });
        }

        // ================================================================ updates
        void CheckUpdate(bool manual)
        {
            if (!Updater.Configured) { if (manual) Toast(L.T("update_not_configured"), "E946"); return; }
            TB("UpdateStatus").Text = L.T("update_checking"); SetVerState("checking");
            UpdateInfo info = null; Exception err = null;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try { info = Updater.Check(); } catch (Exception ex) { err = ex; }
                Ui(() =>
                {
                    if (err != null) { SetVerState("offline"); TB("UpdateStatus").Text = L.T("update_offline"); if (manual) Toast(L.T("update_offline"), "E7BA"); return; }
                    if (info == null) { SetVerState("ok"); TB("UpdateStatus").Text = string.Format(L.T("update_latest"), DateTime.Now.ToString("HH:mm")); if (manual) Toast(L.T("update_none"), "E73E"); return; }
                    pendingUpdate = info; SetVerState("new", info.Version.ToString());
                    TB("UpdateStatus").Text = string.Format(L.T("update_found"), info.Version);
                    TB("UpdateChipText").Text = "v" + info.Version;
                    var chip = E<Border>("UpdateChip");
                    chip.Visibility = Visibility.Visible;
                    chip.BeginAnimation(UIElement.OpacityProperty, Anim(0, 1, 300));
                    if (manual || S.SkippedVersion != info.Version.ToString()) OfferUpdate(info);
                });
            });
        }

        void OfferUpdate(UpdateInfo info)
        {
            string notes = (info.Notes ?? "").Trim();
            if (notes.Length > 600) notes = notes.Substring(0, 597) + "...";
            string msg = string.Format(L.T("update_q_d"), AppInfo.Version, info.Version) + (notes.Length > 0 ? "\n\n" + notes : "");
            Ask(string.Format(L.T("update_q"), info.Version), msg, L.T("update_now"), "E896", false, () =>
            {
                if (lastDialogChecked) { S.SkippedVersion = info.Version.ToString(); QueueSave(); return; }
                ApplyUpdate(info);
            }, L.T("skip_version"));
        }

        void ApplyUpdate(UpdateInfo info)
        {
            ApplyUpdateCore(info, Updater.DownloadAndApply, path =>
            {
                SaveNow();
                Installer.UpdateRegistryVersion();
                using (var process = Process.Start(new ProcessStartInfo(path, "--updated") { UseShellExecute = true }))
                    return process != null;
            }, App.ReleaseMutex, () => { QuitRequested = true; W.Close(); });
        }

        void ApplyUpdateCore(UpdateInfo info, Func<UpdateInfo, Action<double>, string> download,
            Func<string, bool> launch, Action releaseInstance, Action close)
        {
            string exe = null;
            bool restartLaunched = false;
            Action showFailure = () =>
            {
                SetOvItem("dl", ItemState.Skipped, L.T("failed"));
                ShowDone(L.T("update_failed"),
                    Tx("Check the installed version before retrying.", "Semak versi yang dipasang sebelum mencuba lagi."),
                    0, true, "", new List<Tuple<string, string>>(),
                    new List<Tuple<string, bool>> { Tuple.Create(L.T("update_failed_note"), true) }, "error");
            };
            Action showRestartFailure = () =>
            {
                ShowDone(Tx("KEMAS could not restart", "Gagal memulakan semula KEMAS"),
                    Tx("The update was applied. Close and reopen KEMAS manually, then verify its version.",
                        "Kemas kini telah dipasang. Tutup dan buka semula KEMAS secara manual, kemudian semak versinya."),
                    0, true, "", new List<Tuple<string, string>>(),
                    new List<Tuple<string, bool>> { Tuple.Create(Tx("The running app has been kept open.", "Aplikasi yang sedang berjalan dikekalkan terbuka."), true) }, "error");
            };
            RunMaintenanceCore(() =>
            {
                ShowOverlay(L.T("ov_update"), string.Format(L.T("ov_update_d"), info.Version), new List<Tuple<string, string>>
                    { Tuple.Create("dl", L.T("upd_download")), Tuple.Create("verify", L.T("upd_verify")), Tuple.Create("install", L.T("upd_install")) });
                BT("BtnStop").IsEnabled = false;
            }, () =>
            {
                Ui(() => SetOvItem("dl", ItemState.Working, "0%"));
                exe = download(info, p => Ui(() => { OvProgress(p * 90); SetOvItem("dl", ItemState.Working, (p * 100).ToString("0") + "%"); }));
            }, () =>
            {
                if (exe == null)
                {
                    showFailure();
                    return;
                }
                SetOvItem("dl", ItemState.Done, L.T("done_word")); SetOvItem("verify", ItemState.Done, L.T("done_word")); SetOvItem("install", ItemState.Done, L.T("done_word"));
                OvProgress(100); OvStep(L.T("restarting"));
                // The replacement process waits for the existing instance mutex.
                // A failed launch must leave the running instance and its mutex intact.
                try
                {
                    if (!launch(exe)) { showRestartFailure(); return; }
                    releaseInstance();
                    restartLaunched = true;
                }
                catch (Exception ex)
                {
                    global::Kemas.Log.Error("Update restart", ex);
                    showRestartFailure();
                }
            }, err => showFailure(), () =>
            {
                // Same dispatcher callback, after the shared lease is released.
                if (restartLaunched) close();
            });
        }

        // ================================================================ install / uninstall
        void OfferInstall()
        {
            if (AppInfo.IsStore || Installer.IsInstalledCopy || S.InstallOffered || App.Portable) return;
            S.InstallOffered = true; QueueSave();
            Ask(L.T("install_q"), L.T("install_q_d"), L.T("install"), "E896", false, RequestInstallNow);
        }

        void RequestInstall() { Ask(L.T("install_q"), L.T("install_q_d"), L.T("install"), "E896", false, RequestInstallNow); }

        void RequestInstallNow()
        {
            try
            {
                Installer.Install();
                if (S.StartWithWindows) Tasks.SetStartup(true);
                if (S.AutoClean != "off") Tasks.SetAutoClean(S.AutoClean);
                Ask(L.T("installed_title"), L.T("installed_d"), L.T("open_installed"), "E73E", false, () =>
                {
                    App.ReleaseMutex();
                    try { Process.Start(new ProcessStartInfo(Installer.InstalledExe, "--updated") { UseShellExecute = true }); } catch { }
                    QuitRequested = true; W.Close();
                });
            }
            catch (Exception ex) { Toast(L.T("install_fail") + " " + ex.Message, "E7BA"); global::Kemas.Log.Error("Install", ex); }
        }

        void RequestSelfUninstall()
        {
            Ask(L.T("self_uninstall_q"), L.T("self_uninstall_d"), L.T("uninstall"), "E74D", true, () =>
            {
                Installer.Uninstall(lastDialogChecked);
                QuitRequested = true; W.Close();
            }, L.T("remove_data"));
        }
    }
}
