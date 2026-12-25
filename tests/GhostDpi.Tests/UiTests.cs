using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using GhostDpi;
using Xunit;

namespace GhostDpi.Tests
{
    /// <summary>
    /// Renders both windows at several DPI scales and themes, saves screenshots under
    /// TestResults/screens and checks that every text fits its control and nothing overlaps.
    /// </summary>
    public class LayoutTests
    {
        public static readonly float[] Scales = { 1f, 1.25f, 1.5f, 2f };

        private static readonly string ScreenDir = Path.Combine(Paths.RepoRoot(), "TestResults", "screens");

        public static IEnumerable<object[]> Variants()
        {
            foreach (var scale in Scales)
            {
                yield return new object[] { scale, false };
                yield return new object[] { scale, true };
            }
        }

        private static IEnumerable<KeyValuePair<string, UiState>> MainStates()
        {
            UiInputs Inputs(SvcState s) => new UiInputs
            {
                State = s,
                Verified = true,
                Scope = ProtectionScope.Browser, // the longest texts
                ProfileText = new ServiceProfile(MethodCatalog.Find("ttl3"), ProtectionScope.Browser,
                    new DnsSelection(DnsCatalog.Find("opendns"), DnsCatalog.Find("quad9"))).Describe(),
            };
            yield return Pair("running", UiStateMapper.Map(Inputs(SvcState.Running)));
            var degraded = Inputs(SvcState.Running);
            degraded.Degraded = true;
            yield return Pair("degraded", UiStateMapper.Map(degraded));
            var first = Inputs(SvcState.NotInstalled);
            first.Verified = false;
            yield return Pair("first", UiStateMapper.Map(first));
            var tuning = Inputs(SvcState.Stopped);
            tuning.Tuning = true;
            tuning.BusyText = "Otomatik ayarlanıyor (12/16)";
            tuning.BusyDetail = "TTL 3 (Superonline alternatif) (DNS'siz) deneniyor...";
            yield return Pair("tuning", UiStateMapper.Map(tuning));
        }

        private static KeyValuePair<string, UiState> Pair(string name, UiState state)
        {
            return new KeyValuePair<string, UiState>(name, state);
        }

        [Theory]
        [MemberData(nameof(Variants))]
        public void MainWindowFitsAtEveryScale(float scale, bool light)
        {
            Sta.Run(() =>
            {
                using (var h = new Harness(settings: new Settings { LightTheme = light, MethodVerified = true }))
                using (var form = new MainForm(h.Controller, false, false, scale))
                {
                    form.CreateControl();
                    // on a small screen the factor is reduced so the whole window stays visible
                    var factor = form.ScaleFactor;
                    Assert.InRange(factor, UiScale.MinimumFactor, scale);
                    Assert.Equal(new Size((int)Math.Round(MainForm.LogicalWidth * factor), (int)Math.Round(MainForm.LogicalHeight * factor)),
                        form.ClientSize);
                    form.ShowUpdate("v3.2", "https://github.com/mehmetenesturan/ghostdpi/releases/latest");
                    foreach (var state in MainStates())
                    {
                        form.RenderState(state.Value);
                        CheckLayout(form, factor);
                        Save(form, "main", scale, light, state.Key);
                    }
                }
            });
        }

        [Theory]
        [MemberData(nameof(Variants))]
        public void SettingsWindowFitsAtEveryScale(float scale, bool light)
        {
            Sta.Run(() =>
            {
                using (var h = new Harness(settings: new Settings { MethodId = "ttl3", MethodVerified = false, Scope = ProtectionScope.Browser }))
                using (var form = new SettingsForm(h.Controller, light ? Theme.Light : Theme.Dark, scale, false))
                {
                    form.CreateControl();
                    Assert.InRange(form.ScaleFactor, UiScale.MinimumFactor, scale);
                    CheckLayout(form, form.ScaleFactor);
                    Save(form, "settings", scale, light, "default");
                }
            });
        }

        [Fact]
        public void EveryMethodNameFitsTheMethodList()
        {
            Sta.Run(() =>
            {
                using (var h = new Harness())
                using (var form = new SettingsForm(h.Controller, Theme.Dark, 1f, false))
                {
                    form.CreateControl();
                    var combo = Find<ComboBox>(form, "methodCombo");
                    var dns = Find<ComboBox>(form, "dnsCombo");
                    var policy = Find<ComboBox>(form, "policyCombo");
                    foreach (var box in new[] { combo, dns, policy })
                    {
                        foreach (var item in box.Items)
                        {
                            var width = TextRenderer.MeasureText(item.ToString(), box.Font).Width + 26;
                            Assert.True(width <= box.Width, box.Name + ": '" + item + "' needs " + width + " > " + box.Width);
                        }
                    }
                    Assert.Equal(MethodCatalog.All.Count, combo.Items.Count);
                    Assert.Equal(DnsCatalog.Choices.Count, dns.Items.Count);
                    Assert.Equal(3, policy.Items.Count);
                }
            });
        }

        internal static T Find<T>(Control parent, string name) where T : Control
        {
            return (T)parent.Controls.Find(name, true).Single();
        }

        private static void CheckLayout(Form form, float scale)
        {
            var client = form.ClientRectangle;
            var controls = form.Controls.Cast<Control>().Where(c => c.Visible).ToList();
            foreach (var control in controls)
            {
                Assert.True(client.Contains(control.Bounds),
                    control.Name + " " + control.Bounds + " is outside " + client + " at " + scale);
                AssertTextFits(control, scale);
            }
            for (var i = 0; i < controls.Count; i++)
            {
                for (var j = i + 1; j < controls.Count; j++)
                {
                    Assert.False(controls[i].Bounds.IntersectsWith(controls[j].Bounds),
                        controls[i].Name + " overlaps " + controls[j].Name + " at " + scale);
                }
            }
        }

        private static void AssertTextFits(Control control, float scale)
        {
            if (string.IsNullOrEmpty(control.Text))
            {
                return;
            }
            var flags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
            switch (control)
            {
                case CircleButton circle:
                    var single = TextRenderer.MeasureText(circle.Text, circle.Font);
                    Assert.True(single.Width <= circle.Width * 0.75, "circle text too wide: " + circle.Text);
                    break;
                case CheckBox check:
                    var checkText = TextRenderer.MeasureText(check.Text, check.Font);
                    Assert.True(checkText.Width + 20 * scale <= check.Width, check.Name + " text does not fit");
                    Assert.True(checkText.Height <= check.Height, check.Name + " too short");
                    break;
                case ButtonBase button:
                    var buttonText = TextRenderer.MeasureText(button.Text, button.Font);
                    Assert.True(buttonText.Width + 8 * scale <= button.Width,
                        button.Name + " '" + button.Text + "' needs " + buttonText.Width + " > " + button.Width);
                    Assert.True(buttonText.Height <= button.Height, button.Name + " too short");
                    break;
                case Label label:
                    var measured = TextRenderer.MeasureText(label.Text, label.Font, new Size(label.Width, int.MaxValue), flags);
                    Assert.True(measured.Height <= label.Height,
                        label.Name + " '" + label.Text + "' needs " + measured.Height + "px > " + label.Height + " at " + scale);
                    var longestWord = label.Text.Split(' ').Max(w => TextRenderer.MeasureText(w, label.Font).Width);
                    Assert.True(longestWord <= label.Width, label.Name + " has a word wider than the label");
                    break;
            }
        }

        /// <summary>Shows the window off-screen (children only paint once visible) and saves its client area.</summary>
        internal static Bitmap Capture(Form form)
        {
            if (!form.Visible)
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-30000, -30000);
                form.ShowInTaskbar = false;
                form.Show();
            }
            form.Refresh();
            Application.DoEvents();
            using (var whole = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(whole, new Rectangle(Point.Empty, form.Size));
                var origin = form.PointToScreen(Point.Empty);
                var client = new Rectangle(origin.X - form.Left, origin.Y - form.Top, form.ClientSize.Width, form.ClientSize.Height);
                return whole.Clone(client, whole.PixelFormat);
            }
        }

        private static void Save(Form form, string name, float scale, bool light, string state)
        {
            Directory.CreateDirectory(ScreenDir);
            using (var bitmap = Capture(form))
            {
                var file = string.Format("{0}-{1}-{2:000}-{3}.png", name, light ? "light" : "dark", scale * 100, state);
                bitmap.Save(Path.Combine(ScreenDir, file), ImageFormat.Png);
                AssertNotBlank(bitmap, file);
            }
        }

        /// <summary>A screenshot with a single color means nothing was drawn.</summary>
        private static void AssertNotBlank(Bitmap bitmap, string file)
        {
            var first = bitmap.GetPixel(0, 0).ToArgb();
            var distinct = 0;
            for (var y = 0; y < bitmap.Height; y += 4)
            {
                for (var x = 0; x < bitmap.Width; x += 4)
                {
                    if (bitmap.GetPixel(x, y).ToArgb() != first)
                    {
                        distinct++;
                    }
                }
            }
            Assert.True(distinct > 200, file + " looks blank");
        }
    }

    public class FormBehaviourTests
    {
        [Fact]
        public void MainWindowShowsTheControllerState()
        {
            Sta.Run(() =>
            {
                using (var h = new Harness(settings: new Settings { MethodVerified = true }))
                using (var form = new MainForm(h.Controller, false, false, 1f))
                {
                    form.CreateControl();
                    Assert.Equal("START", LayoutTests.Find<CircleButton>(form, "circle").Text);
                    Assert.Equal("●  KAPALI", LayoutTests.Find<Label>(form, "status").Text);
                    Assert.Equal("GhostDPI v" + AppInfo.Version, LayoutTests.Find<Label>(form, "footer").Text);
                    Assert.False(LayoutTests.Find<LinkLabel>(form, "update").Visible);
                }
            });
        }

        [Fact]
        public void CircleClickStartsProtectionAndUpdatesTheWindow()
        {
            Sta.RunAsync(async () =>
            {
                using (var h = new Harness(settings: new Settings { MethodVerified = true, PolicyStored = true }))
                using (var form = new MainForm(h.Controller, false, false, 1f))
                {
                    form.CreateControl();
                    await form.OnCircleClickAsync();
                    Assert.True(h.Control.Running);
                    Application.DoEvents();
                    Assert.Equal("STOP", LayoutTests.Find<CircleButton>(form, "circle").Text);
                    Assert.Equal("●  KORUMA AKTİF", LayoutTests.Find<Label>(form, "status").Text);
                    await form.OnCircleClickAsync();
                    Assert.False(h.Control.Running);
                }
            });
        }

        [Fact]
        public void ThemeComesFromSettings()
        {
            Sta.Run(() =>
            {
                using (var h = new Harness(settings: new Settings { LightTheme = true }))
                using (var form = new MainForm(h.Controller, false, false, 1f))
                {
                    Assert.False(form.CurrentTheme.IsDark);
                    Assert.Equal(Theme.Light.Bg, form.BackColor);
                    Assert.Equal(1f, form.ScaleFactor);
                }
            });
        }

        [Fact]
        public void SettingsWindowReflectsSettings()
        {
            Sta.Run(() =>
            {
                var settings = new Settings
                {
                    MethodId = "mod9",
                    DnsChoice = "quad9",
                    Policy = StartPolicy.Discord,
                    SelfHeal = false,
                    Scope = ProtectionScope.Browser,
                };
                using (var h = new Harness(settings: settings))
                using (var form = new SettingsForm(h.Controller, Theme.Dark, 1f, false))
                {
                    form.CreateControl();
                    Assert.Equal("Mod 9 (QUIC kapalı)", LayoutTests.Find<ComboBox>(form, "methodCombo").SelectedItem.ToString());
                    Assert.Equal("Quad9", LayoutTests.Find<ComboBox>(form, "dnsCombo").SelectedItem.ToString());
                    Assert.Equal("Discord açılınca", LayoutTests.Find<ComboBox>(form, "policyCombo").SelectedItem.ToString());
                    Assert.False(LayoutTests.Find<CheckBox>(form, "selfHeal").Checked);
                    Assert.Equal(Theme.Dark.Accent, LayoutTests.Find<Button>(form, "browserScope").BackColor);
                    Assert.Equal(Theme.Dark.Surface, LayoutTests.Find<Button>(form, "discordScope").BackColor);
                    Assert.Equal(Theme.Dark.Surface, LayoutTests.Find<Button>(form, "generalScope").BackColor);
                    Assert.Contains("henüz doğrulanmadı", LayoutTests.Find<Label>(form, "progress").Text);
                }
            });
        }

        [Fact]
        public void SettingsActionsGoThroughTheController()
        {
            Sta.RunAsync(async () =>
            {
                using (var h = new Harness(FakeServiceControl.InstalledWith(Paths.V30BinaryPath),
                    new Settings { MethodVerified = true, PolicyStored = true }))
                using (var form = new SettingsForm(h.Controller, Theme.Dark, 1f, false))
                {
                    form.CreateControl();
                    await form.ChooseMethodAsync(MethodCatalog.IndexOf("wchk"));
                    Assert.Equal("-7", h.Control.Args);
                    Assert.StartsWith("Yöntem uygulandı", form.ResultText);

                    await form.ChooseScopeAsync(ProtectionScope.Browser);
                    Assert.Contains("--app-list", h.Control.BinaryPath);
                    Assert.Equal("Discord + tarayıcı için uygulandı", form.ResultText);

                    await form.ChooseScopeAsync(ProtectionScope.General);
                    Assert.DoesNotContain("--blacklist", h.Control.BinaryPath);

                    await form.ChooseDnsAsync(DnsCatalog.Choices.ToList().IndexOf("none"));
                    Assert.DoesNotContain("--dns", h.Control.BinaryPath);

                    await form.ChoosePolicyAsync(1);
                    Assert.Equal(System.ServiceProcess.ServiceStartMode.Automatic, h.Control.StartMode);

                    h.Net.Targets = () => false;
                    await form.TestAsync();
                    Assert.Contains("ulaşılamıyor", form.ResultText);

                    h.Net.Targets = () => true;
                    await form.TestAsync();
                    Assert.Contains("erişilebilir", form.ResultText);

                    await form.CheckUpdateAsync();
                    Assert.Contains("Güncelsin", form.ResultText);

                    await form.RemoveAsync();
                    Assert.False(h.Control.Installed);
                    Assert.Equal("Servis kaldırıldı", form.ResultText);
                }
            });
        }

        [Fact]
        public void AutoFindFromSettingsShowsTheResult()
        {
            Sta.RunAsync(async () =>
            {
                using (var h = new Harness())
                using (var form = new SettingsForm(h.Controller, Theme.Light, 1f, false))
                {
                    form.CreateControl();
                    h.WorksWith("mod8");
                    await form.AutoFindAsync();
                    Assert.Contains("Wrong-SEQ + Checksum", form.ResultText);
                    Assert.Equal("Wrong-SEQ + Checksum", LayoutTests.Find<ComboBox>(form, "methodCombo").SelectedItem.ToString());

                    h.Net.Targets = () => false;
                    await form.AutoFindAsync();
                    Assert.Contains("Hiçbir yöntem", form.ResultText);
                }
            });
        }

        [Fact]
        public void ControlsAreDisabledWhileBusy()
        {
            Sta.RunAsync(async () =>
            {
                using (var h = new Harness(settings: new Settings { MethodVerified = true }))
                using (var form = new SettingsForm(h.Controller, Theme.Dark, 1f, false))
                {
                    form.CreateControl();
                    var methodCombo = LayoutTests.Find<ComboBox>(form, "methodCombo");
                    var sawDisabled = false;
                    h.Controller.StateChanged += (s, e) =>
                    {
                        if (h.Controller.IsBusy)
                        {
                            sawDisabled |= !methodCombo.Enabled;
                        }
                    };
                    await h.Controller.StartAsync(true);
                    Assert.True(sawDisabled);
                    Assert.True(methodCombo.Enabled);
                }
            });
        }

        [Fact]
        public void ClosedSettingsWindowStopsListening()
        {
            Sta.RunAsync(async () =>
            {
                using (var h = new Harness(settings: new Settings { MethodVerified = true }))
                {
                    var form = new SettingsForm(h.Controller, Theme.Dark, 1f, false);
                    form.CreateControl();
                    form.Dispose();
                    await h.Controller.StartAsync(true); // must not touch the disposed form
                    Assert.True(h.Control.Running);
                }
            });
        }
    }

    public class CircleButtonTests
    {
        [Theory]
        [InlineData(100, 100, true)]
        [InlineData(5, 100, true)]
        [InlineData(2, 2, false)]
        [InlineData(198, 198, false)]
        [InlineData(20, 20, false)]
        [InlineData(40, 40, true)]
        public void HitTestUsesTheCircle(int x, int y, bool inside)
        {
            using (var button = new CircleButton { Size = new Size(200, 200) })
            {
                Assert.Equal(inside, button.IsInside(new Point(x, y)));
            }
        }

        [Fact]
        public void EmptyButtonHasNoHitArea()
        {
            using (var button = new CircleButton { Size = Size.Empty })
            {
                Assert.False(button.IsInside(Point.Empty));
            }
        }

        [Fact]
        public void ClicksAreRaisedOnlyWhenEnabled()
        {
            using (var button = new CircleButton())
            {
                var clicks = 0;
                button.Click += (s, e) => clicks++;
                button.PerformClick();
                button.Enabled = false;
                button.PerformClick();
                Assert.Equal(1, clicks);
            }
        }

        [Fact]
        public void AccessibleNameFollowsText()
        {
            using (var button = new CircleButton { Text = "START" })
            {
                Assert.Equal("START", button.AccessibleName);
                Assert.Equal(AccessibleRole.PushButton, button.AccessibleRole);
                Assert.True(button.TabStop);
            }
        }

        [Theory]
        [InlineData(250, 30, 255)]
        [InlineData(10, -30, 0)]
        [InlineData(100, 22, 122)]
        public void ShadeClamps(int value, int delta, int expected)
        {
            Assert.Equal(expected, CircleButton.Shade(Color.FromArgb(value, value, value), delta).R);
        }

        [Fact]
        public void PaintsAntiAliasedCircleWithText()
        {
            Sta.Run(() =>
            {
                using (var form = new Form())
                using (var button = new CircleButton { Size = new Size(120, 120), Fill = Theme.Green, BackColor = Color.Black, Text = "GO" })
                {
                    form.Controls.Add(button);
                    form.CreateControl();
                    using (var bitmap = new Bitmap(120, 120))
                    {
                        button.DrawToBitmap(bitmap, new Rectangle(0, 0, 120, 120));
                        Assert.Equal(Color.Black.ToArgb(), bitmap.GetPixel(2, 2).ToArgb());
                        var center = bitmap.GetPixel(60, 20);
                        Assert.True(center.G > center.R, "fill color expected inside the circle");
                    }
                }
            });
        }
    }

    public class ThemeAndIconTests
    {
        [Theory]
        [InlineData(Tone.Positive)]
        [InlineData(Tone.Negative)]
        [InlineData(Tone.Neutral)]
        [InlineData(Tone.Warning)]
        public void ToneColorsAreReadableOnBothThemes(object value)
        {
            var tone = (Tone)value;
            foreach (var theme in new[] { Theme.Dark, Theme.Light })
            {
                Assert.True(Contrast(theme.ForTone(tone), theme.Bg) >= 2.5, tone + " on " + (theme.IsDark ? "dark" : "light"));
            }
            Assert.True(Contrast(Color.White, Theme.ButtonFill(tone)) >= 2.2, "white on " + tone);
        }

        [Fact]
        public void DimTextIsReadable()
        {
            Assert.True(Contrast(Theme.Dark.TextDim, Theme.Dark.Bg) >= 4.5);
            Assert.True(Contrast(Theme.Light.TextDim, Theme.Light.Bg) >= 4.5);
        }

        [Theory]
        [InlineData(16)]
        [InlineData(20)]
        [InlineData(24)]
        [InlineData(32)]
        [InlineData(4)]
        public void TrayIconsAreCreatedAtTheRequestedSize(int size)
        {
            using (var icon = IconFactory.CreateTrayIcon(Theme.Green, size))
            {
                Assert.Equal(Math.Max(16, size), icon.Width);
            }
        }

        [Fact]
        public void CornerIconsDrawWithoutErrorsAtAnySize()
        {
            foreach (var size in new[] { 44, 55, 66, 88 })
            {
                using (var bitmap = new Bitmap(size, size))
                using (var g = Graphics.FromImage(bitmap))
                {
                    CornerIcons.DrawGear(g, bitmap.Size, Color.White);
                    CornerIcons.DrawSun(g, bitmap.Size, Color.White);
                    CornerIcons.DrawMoon(g, bitmap.Size, Color.White);
                    Assert.NotEqual(0, bitmap.GetPixel(size / 2, size / 2 - (int)(6.5 * size / 44.0)).A);
                }
            }
        }

        [Theory]
        [InlineData(1.25f, 1366, 728, 1.25f, false)] // 1366x768 laptop: 720+chrome does not fit at 125%
        [InlineData(1.0f, 1366, 728, 1.0f, true)]
        [InlineData(2.0f, 2560, 1400, 2.0f, true)]   // 1440p at 200% fits
        [InlineData(1.5f, 1024, 738, 1.5f, false)]   // CI runner screen
        [InlineData(3.0f, 800, 560, 1f, false)]      // tiny screen: floor
        public void ScaleIsReducedOnlyWhenTheWindowWouldNotFit(float desired, int width, int height, float max, bool unchanged)
        {
            var chrome = new Size(16, 60);
            var logical = new Size(MainForm.LogicalWidth, MainForm.LogicalHeight);
            var factor = UiScale.Fit(desired, logical, new Size(width, height), chrome);
            Assert.True(factor <= max + 0.0001f);
            Assert.True(factor >= UiScale.MinimumFactor);
            if (unchanged)
            {
                Assert.Equal(desired, factor);
            }
            else if (factor > UiScale.MinimumFactor)
            {
                Assert.True(logical.Height * factor + chrome.Height <= height + 0.5f, "window must fit: " + factor);
            }
        }

        [Fact]
        public void FitIgnoresAnUnknownScreen()
        {
            Assert.Equal(1.5f, UiScale.Fit(1.5f, new Size(400, 576), Size.Empty, new Size(16, 60)));
            Assert.Equal(1f, UiScale.Fit(0f, new Size(400, 576), new Size(4000, 4000), new Size(16, 60)));
        }

        [Fact]
        public void UiScaleRoundsAndCreatesPixelFonts()
        {
            using (var ui = new UiScale(1.5f))
            {
                Assert.Equal(15, ui.S(10));
                Assert.Equal(new Rectangle(3, 6, 9, 12), ui.Rect(2, 4, 6, 8));
                var font = ui.Font(9f);
                Assert.Equal(GraphicsUnit.Pixel, font.Unit);
                Assert.Equal(18f, font.Size, 2);
            }
            Assert.Equal(1f, new UiScale(0).Factor);
            Assert.InRange(UiScale.SystemFactor(), 1f, 4f);
        }

        private static double Contrast(Color a, Color b)
        {
            double L(Color c)
            {
                double Ch(int v)
                {
                    var s = v / 255.0;
                    return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
                }
                return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
            }
            var la = L(a);
            var lb = L(b);
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }
    }
}
