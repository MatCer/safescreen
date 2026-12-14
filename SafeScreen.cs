using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("AWAKE SafeScreen")]
[assembly: AssemblyDescription("Zmenší obraz nad poškodený spodný pás monitora.")]
[assembly: AssemblyCompany("AWAKE")]
[assembly: AssemblyProduct("AWAKE SafeScreen")]
[assembly: AssemblyVersion("2.0.1.0")]

namespace Awake.SafeScreen
{
    internal static class SafeScreenSettings
    {
        internal const int DefaultBottomStrip = 110;
        internal const int MinimumVisibleHeight = 480;
        internal const int TrialSeconds = 15;

        internal const string RunValueName = "AWAKE SafeScreen";
        internal const string RegistryPath = @"Software\AWAKE\SafeScreen";
        internal const string MutexName = @"Local\AWAKE.SafeScreen.v1";
        internal const string StopEventName = @"Local\AWAKE.SafeScreen.Stop.v1";
        internal const string ReloadEventName = @"Local\AWAKE.SafeScreen.Reload.v1";
        internal const string ShowSettingsEventName = @"Local\AWAKE.SafeScreen.ShowSettings.v1";
    }

    internal static class SafeScreenBrand
    {
        private static Icon appIcon;

        internal static Icon AppIcon
        {
            get
            {
                if (appIcon == null)
                {
                    try
                    {
                        Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(
                            "Awake.SafeScreen.SafeScreen.ico");
                        if (stream != null)
                        {
                            appIcon = new Icon(stream);
                        }
                    }
                    catch (Exception)
                    {
                        appIcon = null;
                    }

                    if (appIcon == null)
                    {
                        appIcon = SystemIcons.Application;
                    }
                }

                return appIcon;
            }
        }
    }

    // Identita monitora podľa EDID (výrobca, model, sériové číslo) a cesty zariadenia.
    // Číslo \\.\DISPLAYn sa zámerne nikde neukladá.
    internal sealed class MonitorIdentity
    {
        internal string DevicePath = "";
        internal string Name = "";
        internal bool EdidValid;
        internal int Manufacturer;
        internal int Product;
        internal long Serial;

        internal bool HasSamePath(MonitorIdentity other)
        {
            return DevicePath.Length > 0 &&
                string.Equals(DevicePath, other.DevicePath, StringComparison.OrdinalIgnoreCase);
        }

        // Vráti index uloženého monitora medzi pripojenými, alebo -1.
        // Iný monitor na tom istom porte má iné EDID aj inú cestu, takže sa nikdy nezhoduje.
        internal static int FindMatch(MonitorIdentity saved, IList<MonitorIdentity> connected)
        {
            if (saved == null)
            {
                return -1;
            }

            int found = -1;
            int count = 0;
            int index;
            for (index = 0; index < connected.Count; index++)
            {
                MonitorIdentity candidate = connected[index];
                bool same = saved.EdidValid
                    ? candidate.EdidValid &&
                        candidate.Manufacturer == saved.Manufacturer &&
                        candidate.Product == saved.Product &&
                        (saved.Serial == 0 || candidate.Serial == 0 || candidate.Serial == saved.Serial)
                    : candidate.HasSamePath(saved);
                if (!same)
                {
                    continue;
                }

                if (candidate.HasSamePath(saved))
                {
                    return index;
                }

                found = index;
                count++;
            }

            // Dva rovnaké monitory bez sériového čísla a ani jeden na pôvodnom porte: radšej nič.
            return count == 1 ? found : -1;
        }
    }

    internal sealed class GuardSettings
    {
        internal bool Enabled = true;
        internal int Bottom = SafeScreenSettings.DefaultBottomStrip;
        // Zmenšenie sa automaticky použije len vtedy, keď ho používateľ potvrdil v skúške.
        internal bool Confirmed;
        // Náhradný režim: ak zmenšenie výstupu nejde, rezervovať pás aspoň pre okná (AppBar).
        internal bool WindowsOnly;
        internal MonitorIdentity Monitor;

        internal GuardSettings Clone()
        {
            return (GuardSettings)MemberwiseClone();
        }

        internal static GuardSettings Load()
        {
            GuardSettings settings = new GuardSettings();
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    SafeScreenSettings.RegistryPath,
                    false))
                {
                    if (key == null)
                    {
                        return settings;
                    }

                    settings.Enabled = ReadInteger(key, "Enabled", 1) != 0;
                    settings.Bottom = Math.Max(1, ReadInteger(key, "Bottom", settings.Bottom));
                    settings.Confirmed = ReadInteger(key, "Confirmed", 0) != 0;
                    settings.WindowsOnly = ReadInteger(key, "WindowsOnly", 0) != 0;

                    string path = key.GetValue("MonitorPath") as string;
                    if (!string.IsNullOrEmpty(path))
                    {
                        MonitorIdentity monitor = new MonitorIdentity();
                        monitor.DevicePath = path;
                        monitor.Name = key.GetValue("MonitorName") as string ?? "";
                        monitor.EdidValid = ReadInteger(key, "MonitorEdidValid", 0) != 0;
                        monitor.Manufacturer = ReadInteger(key, "MonitorManufacturer", 0);
                        monitor.Product = ReadInteger(key, "MonitorProduct", 0);
                        long serial;
                        long.TryParse(key.GetValue("MonitorSerial") as string, out serial);
                        monitor.Serial = serial;
                        settings.Monitor = monitor;
                    }
                }
            }
            catch (Exception exception)
            {
                SafeScreenLog.Write("Nastavenia sa nepodarilo načítať, použité predvolené: " + exception.Message);
            }

            return settings;
        }

        internal void Save()
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(
                SafeScreenSettings.RegistryPath))
            {
                if (key == null)
                {
                    throw new InvalidOperationException("Nepodarilo sa otvoriť kľúč nastavení SafeScreen.");
                }

                key.SetValue("Enabled", Enabled ? 1 : 0, RegistryValueKind.DWord);
                key.SetValue("Bottom", Bottom, RegistryValueKind.DWord);
                key.SetValue("Confirmed", Confirmed ? 1 : 0, RegistryValueKind.DWord);
                key.SetValue("WindowsOnly", WindowsOnly ? 1 : 0, RegistryValueKind.DWord);
                if (Monitor != null)
                {
                    key.SetValue("MonitorPath", Monitor.DevicePath, RegistryValueKind.String);
                    key.SetValue("MonitorName", Monitor.Name, RegistryValueKind.String);
                    key.SetValue("MonitorEdidValid", Monitor.EdidValid ? 1 : 0, RegistryValueKind.DWord);
                    key.SetValue("MonitorManufacturer", Monitor.Manufacturer, RegistryValueKind.DWord);
                    key.SetValue("MonitorProduct", Monitor.Product, RegistryValueKind.DWord);
                    key.SetValue("MonitorSerial", Monitor.Serial.ToString(), RegistryValueKind.String);
                }
            }
        }

        private static int ReadInteger(RegistryKey key, string name, int fallback)
        {
            object value = key.GetValue(name, fallback);
            try
            {
                return Convert.ToInt32(value);
            }
            catch (Exception)
            {
                return fallback;
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                if (HasArgument(args, "--selftest"))
                {
                    return SelfTest.Run();
                }

                if (HasArgument(args, "--install"))
                {
                    InstallAutostart();
                    return 0;
                }

                if (HasArgument(args, "--uninstall"))
                {
                    RemoveAutostart();
                    SignalEvent(SafeScreenSettings.StopEventName);
                    return 0;
                }

                if (HasArgument(args, "--stop"))
                {
                    return SignalEvent(SafeScreenSettings.StopEventName) ? 0 : 1;
                }

                bool showSettingsAtStart = HasArgument(args, "--show-settings");
                bool enable = HasArgument(args, "--enable");
                if (enable || HasArgument(args, "--disable"))
                {
                    GuardSettings changed = GuardSettings.Load();
                    changed.Enabled = enable;
                    changed.Save();
                    if (SignalEvent(SafeScreenSettings.ReloadEventName))
                    {
                        return 0;
                    }
                }

                if (showSettingsAtStart && SignalEvent(SafeScreenSettings.ShowSettingsEventName))
                {
                    return 0;
                }

                NativeMethods.TryEnablePerMonitorDpiAwareness();

                bool createdNew;
                using (Mutex mutex = new Mutex(true, SafeScreenSettings.MutexName, out createdNew))
                {
                    if (!createdNew)
                    {
                        return 0;
                    }

                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);

                    using (EventWaitHandle stopEvent = new EventWaitHandle(
                        false,
                        EventResetMode.AutoReset,
                        SafeScreenSettings.StopEventName))
                    using (EventWaitHandle reloadEvent = new EventWaitHandle(
                        false,
                        EventResetMode.AutoReset,
                        SafeScreenSettings.ReloadEventName))
                    using (EventWaitHandle showSettingsEvent = new EventWaitHandle(
                        false,
                        EventResetMode.AutoReset,
                        SafeScreenSettings.ShowSettingsEventName))
                    {
                        SafeScreenLog.Write("SafeScreen spustený.");
                        Application.Run(new SafeScreenContext(
                            stopEvent,
                            reloadEvent,
                            showSettingsEvent,
                            showSettingsAtStart));
                    }
                }

                SafeScreenLog.Write("SafeScreen ukončený.");
                return 0;
            }
            catch (Exception exception)
            {
                SafeScreenLog.Write("Kritická chyba: " + exception);
                return 2;
            }
        }

        private static bool HasArgument(string[] args, string expected)
        {
            int index;
            for (index = 0; index < args.Length; index++)
            {
                if (string.Equals(args[index], expected, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        internal static bool IsAutostartEnabled()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run"))
            {
                if (key == null)
                {
                    return false;
                }

                string current = key.GetValue(SafeScreenSettings.RunValueName) as string;
                string expected = "\"" + Assembly.GetExecutingAssembly().Location + "\"";
                return string.Equals(current, expected, StringComparison.OrdinalIgnoreCase);
            }
        }

        internal static void InstallAutostart()
        {
            string executable = Assembly.GetExecutingAssembly().Location;
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run"))
            {
                if (key == null)
                {
                    throw new InvalidOperationException("Nepodarilo sa otvoriť kľúč Run aktuálneho používateľa.");
                }

                key.SetValue(
                    SafeScreenSettings.RunValueName,
                    "\"" + executable + "\"",
                    RegistryValueKind.String);
            }

            SafeScreenLog.Write("Spúšťanie po prihlásení zapnuté: " + executable);
        }

        internal static void RemoveAutostart()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run",
                true))
            {
                if (key != null)
                {
                    key.DeleteValue(SafeScreenSettings.RunValueName, false);
                }
            }

            SafeScreenLog.Write("Spúšťanie po prihlásení vypnuté.");
        }

        private static bool SignalEvent(string eventName)
        {
            try
            {
                using (EventWaitHandle commandEvent = EventWaitHandle.OpenExisting(eventName))
                {
                    commandEvent.Set();
                    return true;
                }
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                return false;
            }
        }
    }

    internal sealed class SafeScreenContext : ApplicationContext
    {
        private readonly EventWaitHandle stopEvent;
        private readonly EventWaitHandle reloadEvent;
        private readonly EventWaitHandle showSettingsEvent;
        private readonly EdgeBar bar;
        private readonly System.Windows.Forms.Timer evaluateTimer;
        private readonly System.Windows.Forms.Timer watchdogTimer;
        private readonly NotifyIcon trayIcon;
        private readonly MenuItem enabledMenuItem;
        private readonly MenuItem statusMenuItem;
        private readonly MenuItem windowsOnlyMenuItem;
        private readonly MenuItem autostartMenuItem;
        private GuardSettings settings;
        private Rectangle barMonitor;
        private bool barShown;
        private bool barDirty;
        private bool shrinkApplied;
        private string shrinkFailure;
        private bool busy;
        private bool closing;

        internal SafeScreenContext(
            EventWaitHandle stopEvent,
            EventWaitHandle reloadEvent,
            EventWaitHandle showSettingsEvent,
            bool showSettingsAtStart)
        {
            this.stopEvent = stopEvent;
            this.reloadEvent = reloadEvent;
            this.showSettingsEvent = showSettingsEvent;
            settings = GuardSettings.Load();

            uint callbackMessage = NativeMethods.RegisterWindowMessage(
                "AWAKE.SafeScreen.AppBar.Callback.v1");
            uint taskbarCreatedMessage = NativeMethods.RegisterWindowMessage("TaskbarCreated");
            if (callbackMessage == 0 || taskbarCreatedMessage == 0)
            {
                throw new InvalidOperationException("Nepodarilo sa zaregistrovať správy okien SafeScreen.");
            }

            bar = new EdgeBar(callbackMessage, taskbarCreatedMessage, delegate { barDirty = true; });
            IntPtr barHandle = bar.Handle; // okno musí existovať, aby sa dali udalosti preposielať na UI vlákno

            // Po zmene displejov chvíľu počkáme, kým Windows dokončí vlastnú konfiguráciu.
            evaluateTimer = new System.Windows.Forms.Timer();
            evaluateTimer.Interval = 1500;
            evaluateTimer.Tick += delegate { evaluateTimer.Stop(); Evaluate(false); };

            watchdogTimer = new System.Windows.Forms.Timer();
            watchdogTimer.Interval = 1000;
            watchdogTimer.Tick += OnWatchdogTimer;

            ContextMenu trayMenu = new ContextMenu();
            enabledMenuItem = new MenuItem("Zmenšenie obrazu zapnuté", OnToggleEnabled);
            statusMenuItem = new MenuItem();
            statusMenuItem.Enabled = false;
            trayMenu.MenuItems.Add(enabledMenuItem);
            trayMenu.MenuItems.Add(statusMenuItem);
            trayMenu.MenuItems.Add("-");
            trayMenu.MenuItems.Add(new MenuItem(
                "Nastaviť monitor a výšku pásu…",
                delegate { ShowSetup(); }));
            windowsOnlyMenuItem = new MenuItem(
                "Náhradný režim: rezervovať pás len pre okná",
                OnToggleWindowsOnly);
            trayMenu.MenuItems.Add(windowsOnlyMenuItem);
            trayMenu.MenuItems.Add("-");
            autostartMenuItem = new MenuItem("Spúšťať po prihlásení do Windows", OnToggleAutostart);
            trayMenu.MenuItems.Add(autostartMenuItem);
            trayMenu.MenuItems.Add(new MenuItem(
                "Použiť znova teraz",
                delegate { Evaluate(true); }));
            trayMenu.MenuItems.Add(new MenuItem(
                "Ukončiť a obnoviť pôvodný obraz",
                delegate { Shutdown(true); }));

            trayIcon = new NotifyIcon();
            trayIcon.Icon = SafeScreenBrand.AppIcon;
            trayIcon.ContextMenu = trayMenu;
            trayIcon.DoubleClick += delegate { ShowSetup(); };
            trayIcon.Visible = true;

            Evaluate(false);
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            SystemEvents.SessionEnding += OnSessionEnding;
            watchdogTimer.Start();

            if (showSettingsAtStart || settings.Monitor == null)
            {
                ShowSetup();
            }
        }

        private void OnToggleEnabled(object sender, EventArgs eventArgs)
        {
            settings.Enabled = !settings.Enabled;
            settings.Save();
            Evaluate(true);
        }

        private void OnToggleWindowsOnly(object sender, EventArgs eventArgs)
        {
            settings.WindowsOnly = !settings.WindowsOnly;
            settings.Save();
            Evaluate(true);
        }

        private void OnToggleAutostart(object sender, EventArgs eventArgs)
        {
            if (Program.IsAutostartEnabled())
            {
                Program.RemoveAutostart();
            }
            else
            {
                Program.InstallAutostart();
            }

            autostartMenuItem.Checked = Program.IsAutostartEnabled();
        }

        private void ShowSetup()
        {
            if (closing || busy)
            {
                return;
            }

            // Počas dialógu a skúšky sa nič neaplikuje automaticky a náhradný pás nezavadzia.
            busy = true;
            try
            {
                HideBar();
                DisplayState state = DisplayConfig.Query();
                if (state == null || state.Paths.Length == 0)
                {
                    MessageBox.Show(
                        "Windows nevrátil zoznam aktívnych monitorov. Obraz zostal nezmenený.",
                        "SafeScreen",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }

                using (SetupForm dialog = new SetupForm(settings, state))
                {
                    if (dialog.ShowDialog() == DialogResult.OK)
                    {
                        settings = dialog.SelectedSettings;
                        settings.Save();
                        shrinkFailure = null;
                        if (!Program.IsAutostartEnabled())
                        {
                            Program.InstallAutostart();
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                SafeScreenLog.Write("Nastavenie zlyhalo: " + exception);
            }
            finally
            {
                busy = false;
            }

            Evaluate(false);
        }

        // Jediné miesto, ktoré rozhoduje, čo má byť práve použité. Volá sa po štarte,
        // po zmene nastavení a po každej zmene displejov (pripojenie, odpojenie, výmena).
        private void Evaluate(bool userRequested)
        {
            if (closing || busy)
            {
                return;
            }

            if (userRequested)
            {
                shrinkFailure = null;
            }

            DisplayState state = DisplayConfig.Query();
            int index = state == null ? -1 : MonitorIdentity.FindMatch(settings.Monitor, state.Monitors);
            string name = settings.Monitor == null ? "" : settings.Monitor.Name;

            if (index < 0)
            {
                // Nastavený monitor nie je pripojený: iných monitorov sa nedotýkame.
                // Ak by na porte po výmene ostal náš zmenšený režim, vrátime ho.
                HideBar();
                if (shrinkApplied && state != null && DisplayConfig.AnyLooksShrunk(state))
                {
                    DisplayConfig.Restore();
                }

                shrinkApplied = false;
                UpdateTray(settings.Monitor == null
                    ? "Nenastavené – vyberte monitor"
                    : name + ": nepripojený, nič sa nemení");
                return;
            }

            if (!settings.Enabled)
            {
                HideBar();
                if (DisplayConfig.LooksShrunk(state, index))
                {
                    DisplayConfig.Restore();
                }

                shrinkApplied = false;
                UpdateTray(name + ": vypnuté");
                return;
            }

            if (DisplayConfig.IsShrunk(state, index, settings.Bottom))
            {
                shrinkApplied = true;
                HideBar();
                UpdateTray(name + ": obraz zmenšený, pás " + settings.Bottom + " px");
                return;
            }

            if (settings.Confirmed && shrinkFailure == null)
            {
                shrinkFailure = DisplayConfig.Apply(settings.Monitor, settings.Bottom);
                if (shrinkFailure == null)
                {
                    shrinkApplied = true;
                    HideBar();
                    UpdateTray(name + ": obraz zmenšený, pás " + settings.Bottom + " px");
                    return;
                }

                trayIcon.ShowBalloonTip(
                    15000,
                    "SafeScreen – obraz zostal nezmenený",
                    shrinkFailure,
                    ToolTipIcon.Warning);
            }

            if (settings.WindowsOnly)
            {
                ShowBar(DisplayConfig.Bounds(state, index));
                UpdateTray(name + ": len okná (AppBar), pás " + settings.Bottom + " px");
            }
            else
            {
                HideBar();
                UpdateTray(name + (settings.Confirmed
                    ? ": nepodporované – obraz nezmenený"
                    : ": zmenšenie nepotvrdené skúškou"));
            }
        }

        private void UpdateTray(string status)
        {
            enabledMenuItem.Checked = settings.Enabled;
            enabledMenuItem.Text = settings.Enabled
                ? "Zmenšenie obrazu zapnuté"
                : "Zmenšenie obrazu vypnuté";
            windowsOnlyMenuItem.Checked = settings.WindowsOnly;
            autostartMenuItem.Checked = Program.IsAutostartEnabled();
            statusMenuItem.Text = status;

            // NotifyIcon.Text znesie najviac 63 znakov.
            string tip = "SafeScreen – " + status;
            trayIcon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
            SafeScreenLog.Write("Stav: " + status);
        }

        private void ShowBar(Rectangle monitor)
        {
            if (monitor.IsEmpty)
            {
                HideBar();
                return;
            }

            barMonitor = monitor;
            bar.Thickness = settings.Bottom;
            if (!barShown)
            {
                bar.Bounds = Rectangle.FromLTRB(
                    monitor.Left,
                    monitor.Bottom - settings.Bottom,
                    monitor.Right,
                    monitor.Bottom);
                bar.Show();
                barShown = true;
            }

            NativeMethods.PositionAppBar(bar, barMonitor);
        }

        private void HideBar()
        {
            if (barShown)
            {
                NativeMethods.UnregisterAppBar(bar);
                bar.Hide();
                barShown = false;
            }
        }

        private void OnWatchdogTimer(object sender, EventArgs eventArgs)
        {
            if (stopEvent.WaitOne(0))
            {
                Shutdown(true);
                return;
            }

            if (reloadEvent.WaitOne(0))
            {
                settings = GuardSettings.Load();
                Evaluate(true);
            }

            if (showSettingsEvent.WaitOne(0))
            {
                ShowSetup();
            }

            if (barShown && (barDirty || !NativeMethods.IsWorkAreaSafe(barMonitor, settings.Bottom)))
            {
                barDirty = false;
                NativeMethods.PositionAppBar(bar, barMonitor);
            }
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs eventArgs)
        {
            QueueOnUiThread(delegate
            {
                evaluateTimer.Stop();
                evaluateTimer.Start();
            });
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs eventArgs)
        {
            // Zmenšenie sa neukladá do databázy Windows, pri odhlásení ho netreba vracať.
            QueueOnUiThread(delegate { Shutdown(false); });
        }

        private void QueueOnUiThread(Action action)
        {
            if (closing || bar.IsDisposed)
            {
                return;
            }

            try
            {
                if (bar.InvokeRequired)
                {
                    bar.BeginInvoke(action);
                }
                else
                {
                    action();
                }
            }
            catch (InvalidOperationException)
            {
                // UI vlákno sa už ukončuje.
            }
        }

        private void Shutdown(bool restoreImage)
        {
            if (closing)
            {
                return;
            }

            closing = true;
            evaluateTimer.Stop();
            watchdogTimer.Stop();
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.SessionEnding -= OnSessionEnding;

            HideBar();
            if (restoreImage && shrinkApplied)
            {
                DisplayConfig.Restore();
            }

            trayIcon.Visible = false;
            trayIcon.Dispose();
            bar.Close();
            bar.Dispose();
            evaluateTimer.Dispose();
            watchdogTimer.Dispose();
            ExitThread();
        }
    }

    internal sealed class SetupForm : Form
    {
        private sealed class Choice
        {
            internal MonitorIdentity Monitor;
            internal Rectangle Bounds;
            internal Size Signal;

            public override string ToString()
            {
                return string.Format(
                    "{0} – {1} × {2}",
                    Monitor.Name,
                    Signal.Width,
                    Signal.Height);
            }
        }

        private readonly GuardSettings current;
        private readonly ComboBox monitorInput;
        private readonly NumericUpDown stripInput;

        internal SetupForm(GuardSettings current, DisplayState state)
        {
            this.current = current;
            Text = "SafeScreen – poškodený monitor";
            Icon = SafeScreenBrand.AppIcon;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(14);

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.AutoSize = true;
            layout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            layout.ColumnCount = 2;
            Controls.Add(layout);

            layout.Controls.Add(CreateLabel("Poškodený monitor:"), 0, 0);
            monitorInput = new ComboBox();
            monitorInput.DropDownStyle = ComboBoxStyle.DropDownList;
            monitorInput.Width = 340;
            monitorInput.Margin = new Padding(3, 6, 3, 6);
            layout.Controls.Add(monitorInput, 1, 0);

            layout.Controls.Add(CreateLabel("Výška poškodeného pásu dole (px):"), 0, 1);
            stripInput = new NumericUpDown();
            stripInput.Minimum = 1;
            stripInput.Maximum = 4000;
            stripInput.Width = 90;
            stripInput.Margin = new Padding(3, 6, 3, 6);
            layout.Controls.Add(stripInput, 1, 1);

            Label info = CreateLabel(
                "Celá plocha vrátane panela úloh sa zmenší nad pás. Horný okraj zostáva na mieste, " +
                "ostatné monitory sa nemenia.\n\n" +
                "Skúška sa po " + SafeScreenSettings.TrialSeconds + " sekundách sama vráti späť, " +
                "ak ju nepotvrdíte. Nastavenie sa uloží až po potvrdení.");
            info.MaximumSize = new Size(560, 0);
            info.Margin = new Padding(3, 10, 3, 12);
            layout.Controls.Add(info, 0, 2);
            layout.SetColumnSpan(info, 2);

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.AutoSize = true;
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.Dock = DockStyle.Fill;
            Button cancelButton = new Button();
            cancelButton.Text = "Zrušiť";
            cancelButton.AutoSize = true;
            cancelButton.DialogResult = DialogResult.Cancel;
            buttons.Controls.Add(cancelButton);
            Button trialButton = new Button();
            trialButton.Text = "Vyskúšať (" + SafeScreenSettings.TrialSeconds + " s)";
            trialButton.AutoSize = true;
            trialButton.Click += OnTrial;
            buttons.Controls.Add(trialButton);
            layout.Controls.Add(buttons, 0, 3);
            layout.SetColumnSpan(buttons, 2);

            AcceptButton = trialButton;
            CancelButton = cancelButton;

            int selected = MonitorIdentity.FindMatch(current.Monitor, state.Monitors);
            int index;
            for (index = 0; index < state.Paths.Length; index++)
            {
                Choice choice = new Choice();
                choice.Monitor = state.Monitors[index];
                choice.Bounds = DisplayConfig.Bounds(state, index);
                choice.Signal = DisplayConfig.SignalSize(state, index);
                monitorInput.Items.Add(choice);
                if (selected < 0 &&
                    choice.Monitor.Name.IndexOf("AOC", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    selected = index;
                }
            }

            monitorInput.SelectedIndexChanged += delegate { UpdateStripLimit(); };
            monitorInput.SelectedIndex = Math.Max(0, selected);
            stripInput.Value = Math.Max(stripInput.Minimum, Math.Min(stripInput.Maximum, current.Bottom));
        }

        internal GuardSettings SelectedSettings { get; private set; }

        private static Label CreateLabel(string text)
        {
            Label label = new Label();
            label.Text = text;
            label.AutoSize = true;
            label.Anchor = AnchorStyles.Left;
            label.Margin = new Padding(3, 6, 12, 6);
            return label;
        }

        private void UpdateStripLimit()
        {
            Choice choice = monitorInput.SelectedItem as Choice;
            int limit = choice == null
                ? 0
                : choice.Signal.Height - SafeScreenSettings.MinimumVisibleHeight;
            stripInput.Maximum = Math.Max(1, limit);
        }

        private void OnTrial(object sender, EventArgs eventArgs)
        {
            Choice choice = monitorInput.SelectedItem as Choice;
            if (choice == null)
            {
                return;
            }

            GuardSettings selected = current.Clone();
            selected.Enabled = true;
            selected.Monitor = choice.Monitor;
            selected.Bottom = (int)stripInput.Value;

            string failure = DisplayConfig.Apply(selected.Monitor, selected.Bottom);
            if (failure != null)
            {
                DialogResult fallback = MessageBox.Show(
                    this,
                    "Obraz zostal nezmenený.\n\n" + failure + "\n\n" +
                    "Chcete aspoň rezervovať pás pre okná (náhradný režim AppBar)? " +
                    "Panel úloh pritom zostane na spodku obrazovky.",
                    "SafeScreen – zmenšenie nie je podporované",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (fallback == DialogResult.Yes)
                {
                    selected.Confirmed = false;
                    selected.WindowsOnly = true;
                    SelectedSettings = selected;
                    DialogResult = DialogResult.OK;
                }

                return;
            }

            bool keep;
            using (TrialForm trial = new TrialForm(choice.Bounds))
            {
                keep = trial.ShowDialog(this) == DialogResult.OK;
            }

            if (!keep)
            {
                DisplayConfig.Restore();
                return;
            }

            selected.Confirmed = true;
            SelectedSettings = selected;
            DialogResult = DialogResult.OK;
        }
    }

    // Potvrdenie skúšky. Bez kliknutia na „Ponechať“ sa po uplynutí času obraz vráti späť.
    internal sealed class TrialForm : Form
    {
        private readonly System.Windows.Forms.Timer timer;
        private readonly Label countdown;
        private int remaining = SafeScreenSettings.TrialSeconds;

        internal TrialForm(Rectangle monitor)
        {
            Text = "SafeScreen – skúška";
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ControlBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(14);

            FlowLayoutPanel layout = new FlowLayoutPanel();
            layout.AutoSize = true;
            layout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            layout.FlowDirection = FlowDirection.TopDown;
            layout.WrapContents = false;
            Controls.Add(layout);

            Label question = new Label();
            question.AutoSize = true;
            question.MaximumSize = new Size(460, 0);
            question.Margin = new Padding(3, 3, 3, 10);
            question.Text =
                "Je celá plocha vrátane panela úloh viditeľná nad poškodeným pásom " +
                "a hore nič nechýba?";
            layout.Controls.Add(question);

            countdown = new Label();
            countdown.AutoSize = true;
            countdown.Margin = new Padding(3, 3, 3, 10);
            layout.Controls.Add(countdown);

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.AutoSize = true;
            Button revertButton = new Button();
            revertButton.Text = "Vrátiť späť";
            revertButton.AutoSize = true;
            revertButton.DialogResult = DialogResult.Cancel;
            buttons.Controls.Add(revertButton);
            Button keepButton = new Button();
            keepButton.Text = "Ponechať";
            keepButton.AutoSize = true;
            keepButton.DialogResult = DialogResult.OK;
            buttons.Controls.Add(keepButton);
            layout.Controls.Add(buttons);

            // Enter ani Esc nesmú skúšku potvrdiť omylom: predvolené je vrátenie.
            AcceptButton = revertButton;
            CancelButton = revertButton;

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 1000;
            timer.Tick += OnTick;
            Shown += delegate
            {
                // Hore v strede skúšaného monitora, teda určite v zdravej časti.
                Location = new Point(
                    monitor.Left + Math.Max(0, (monitor.Width - Width) / 2),
                    monitor.Top + 60);
                revertButton.Focus();
                timer.Start();
            };
            UpdateCountdown();
        }

        protected override void OnFormClosed(FormClosedEventArgs eventArgs)
        {
            timer.Dispose();
            base.OnFormClosed(eventArgs);
        }

        private void OnTick(object sender, EventArgs eventArgs)
        {
            remaining--;
            if (remaining <= 0)
            {
                timer.Stop();
                DialogResult = DialogResult.Cancel;
                return;
            }

            UpdateCountdown();
        }

        private void UpdateCountdown()
        {
            countdown.Text = "Automatický návrat o " + remaining + " s.";
        }
    }

    internal sealed class DisplayState
    {
        internal DisplayConfig.PathInfo[] Paths;
        internal DisplayConfig.ModeInfo[] Modes;
        // Rovnaké poradie ako Paths.
        internal List<MonitorIdentity> Monitors = new List<MonitorIdentity>();
    }

    // Zmenšenie výstupu cez Windows CCD (QueryDisplayConfig / SetDisplayConfig, virtuálne režimy):
    // plocha dostane výšku o pás menšiu a „desktop image region“ ju umiestni na vrch nezmeneného
    // signálu monitora. Či to ovládač grafiky naozaj podporuje, sa overuje pri každom použití:
    // príznak cesty, SDC_VALIDATE a kontrola výsledku po aplikovaní. Nič sa neukladá do databázy
    // Windows, takže reštart alebo odhlásenie vždy vráti pôvodný obraz.
    internal static class DisplayConfig
    {
        private const uint QueryOnlyActivePaths = 0x00000002;
        private const uint QueryVirtualModeAware = 0x00000010;

        private const uint SetUseDatabaseCurrent = 0x0000000F;
        private const uint SetUseSuppliedDisplayConfig = 0x00000020;
        private const uint SetValidate = 0x00000040;
        private const uint SetApply = 0x00000080;
        private const uint SetVirtualModeAware = 0x00008000;

        internal const uint PathActive = 0x00000001;
        internal const uint PathSupportVirtualMode = 0x00000008;

        internal const uint ModeTypeSource = 1;
        internal const uint ModeTypeTarget = 2;
        internal const uint ModeTypeDesktopImage = 3;

        private const uint RotationIdentity = 1;
        private const uint DeviceInfoGetTargetName = 2;
        private const uint TargetNameEdidIdsValid = 0x00000004;
        private const int ErrorInsufficientBuffer = 122;

        [StructLayout(LayoutKind.Sequential)]
        internal struct Luid
        {
            internal uint LowPart;
            internal int HighPart;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PathSourceInfo
        {
            internal Luid adapterId;
            internal uint id;
            // Virtuálne režimy: dolných 16 bitov cloneGroupId, horných 16 bitov index režimu zdroja.
            internal uint modeInfoIdx;
            internal uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PathTargetInfo
        {
            internal Luid adapterId;
            internal uint id;
            // Virtuálne režimy: dolných 16 bitov index desktop image, horných 16 bitov index režimu cieľa.
            internal uint modeInfoIdx;
            internal uint outputTechnology;
            internal uint rotation;
            internal uint scaling;
            internal uint refreshRateNumerator;
            internal uint refreshRateDenominator;
            internal uint scanLineOrdering;
            internal int targetAvailable;
            internal uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PathInfo
        {
            internal PathSourceInfo sourceInfo;
            internal PathTargetInfo targetInfo;
            internal uint flags;
        }

        // DISPLAYCONFIG_MODE_INFO: hlavička a 48-bajtová únia (zdroj / cieľ / desktop image).
        [StructLayout(LayoutKind.Explicit, Size = 64)]
        internal struct ModeInfo
        {
            [FieldOffset(0)] internal uint infoType;
            [FieldOffset(4)] internal uint id;
            [FieldOffset(8)] internal Luid adapterId;

            // DISPLAYCONFIG_SOURCE_MODE
            [FieldOffset(16)] internal uint sourceWidth;
            [FieldOffset(20)] internal uint sourceHeight;
            [FieldOffset(28)] internal int sourceX;
            [FieldOffset(32)] internal int sourceY;

            // DISPLAYCONFIG_TARGET_MODE: activeSize vo videosignáli
            [FieldOffset(40)] internal uint targetActiveWidth;
            [FieldOffset(44)] internal uint targetActiveHeight;

            // DISPLAYCONFIG_DESKTOP_IMAGE_INFO
            [FieldOffset(16)] internal int pathSourceWidth;
            [FieldOffset(20)] internal int pathSourceHeight;
            [FieldOffset(24)] internal NativeMethods.Rect imageRegion;
            [FieldOffset(40)] internal NativeMethods.Rect imageClip;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct DeviceInfoHeader
        {
            internal uint type;
            internal uint size;
            internal Luid adapterId;
            internal uint id;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct TargetDeviceName
        {
            internal DeviceInfoHeader header;
            internal uint flags;
            internal uint outputTechnology;
            internal ushort edidManufactureId;
            internal ushort edidProductCodeId;
            internal uint connectorInstance;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            internal string monitorFriendlyDeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            internal string monitorDevicePath;
        }

        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(
            uint flags,
            out uint pathCount,
            out uint modeCount);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(
            uint flags,
            ref uint pathCount,
            [In, Out] PathInfo[] paths,
            ref uint modeCount,
            [In, Out] ModeInfo[] modes,
            IntPtr currentTopologyId);

        [DllImport("user32.dll")]
        private static extern int SetDisplayConfig(
            uint pathCount,
            [In] PathInfo[] paths,
            uint modeCount,
            [In] ModeInfo[] modes,
            uint flags);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref TargetDeviceName request);

        internal static DisplayState Query()
        {
            try
            {
                const uint flags = QueryOnlyActivePaths | QueryVirtualModeAware;
                int attempt;
                for (attempt = 0; attempt < 4; attempt++)
                {
                    uint pathCount;
                    uint modeCount;
                    int code = GetDisplayConfigBufferSizes(flags, out pathCount, out modeCount);
                    if (code != 0)
                    {
                        SafeScreenLog.Write("GetDisplayConfigBufferSizes zlyhalo, kód " + code + ".");
                        return null;
                    }

                    DisplayState state = new DisplayState();
                    state.Paths = new PathInfo[pathCount];
                    state.Modes = new ModeInfo[modeCount];
                    code = QueryDisplayConfig(
                        flags,
                        ref pathCount,
                        state.Paths,
                        ref modeCount,
                        state.Modes,
                        IntPtr.Zero);
                    if (code == ErrorInsufficientBuffer)
                    {
                        continue;
                    }

                    if (code != 0)
                    {
                        SafeScreenLog.Write("QueryDisplayConfig zlyhalo, kód " + code + ".");
                        return null;
                    }

                    Array.Resize(ref state.Paths, (int)pathCount);
                    Array.Resize(ref state.Modes, (int)modeCount);
                    int index;
                    for (index = 0; index < state.Paths.Length; index++)
                    {
                        state.Monitors.Add(ReadIdentity(state.Paths[index]));
                    }

                    return state;
                }
            }
            catch (Exception exception)
            {
                SafeScreenLog.Write("Čítanie konfigurácie displejov zlyhalo: " + exception.Message);
            }

            return null;
        }

        // Mierky cesty, s ktorými sa zmenšenie skúša, v tomto poradí: ponechaná, CUSTOM,
        // CENTERED, STRETCHED, ASPECTRATIOCENTEREDMAX, IDENTITY, PREFERRED. Ovládače sa líšia
        // v tom, ktorú pri ploche menšej než signál prijmú.
        private static readonly uint[] Scalings = new uint[] { 0, 5, 2, 3, 4, 1, 128 };

        // Vráti null pri úspechu, inak dôvod po slovensky. Pri neúspechu zostáva obraz nezmenený.
        internal static string Apply(MonitorIdentity monitor, int strip)
        {
            try
            {
                DisplayState state = Query();
                if (state == null)
                {
                    return "Windows nevrátil konfiguráciu displejov.";
                }

                int index = MonitorIdentity.FindMatch(monitor, state.Monitors);
                if (index < 0)
                {
                    return "Vybraný monitor nie je pripojený.";
                }

                int each;
                for (each = 0; each < state.Paths.Length; each++)
                {
                    SafeScreenLog.Write(
                        (each == index ? "Pred zmenou, vybraný: " : "Pred zmenou, iný: ") +
                        Describe(state, each));
                }

                // Najprv sa všetky varianty len overia (SDC_VALIDATE obraz nemení).
                List<PathInfo[]> acceptedPaths = new List<PathInfo[]>();
                List<ModeInfo[]> acceptedModes = new List<ModeInfo[]>();
                int firstCode = 0;
                int variant;
                for (variant = 0; variant < Scalings.Length; variant++)
                {
                    PathInfo[] paths = (PathInfo[])state.Paths.Clone();
                    ModeInfo[] modes = (ModeInfo[])state.Modes.Clone();
                    string failure = Shrink(ref paths, ref modes, index, strip, Scalings[variant]);
                    if (failure != null)
                    {
                        SafeScreenLog.Write("Zmenšenie zamietnuté: " + failure);
                        return failure;
                    }

                    int code = Validate(paths, modes, "plocha hore, mierka " + Scalings[variant]);
                    if (code == 0)
                    {
                        acceptedPaths.Add(paths);
                        acceptedModes.Add(modes);
                    }
                    else if (variant == 0)
                    {
                        firstCode = code;
                    }
                }

                if (acceptedPaths.Count == 0)
                {
                    LogDiagnostics(state, index, strip);
                    return "Windows a ovládač grafiky nepodporujú asymetrické zmenšenie výstupu " +
                        "na tomto monitore (overenie zlyhalo, kód " + firstCode + "). " +
                        "Podrobnosti sú v SafeScreen.log.";
                }

                for (variant = 0; variant < acceptedPaths.Count; variant++)
                {
                    int code = SetDisplayConfig(
                        (uint)acceptedPaths[variant].Length,
                        acceptedPaths[variant],
                        (uint)acceptedModes[variant].Length,
                        acceptedModes[variant],
                        SetUseSuppliedDisplayConfig | SetVirtualModeAware | SetApply);
                    DisplayState after = Query();
                    int afterIndex = after == null
                        ? -1
                        : MonitorIdentity.FindMatch(monitor, after.Monitors);
                    SafeScreenLog.Write(
                        "Po zmene (kód " + code + "): " +
                        (afterIndex < 0 ? "monitor sa nenašiel" : Describe(after, afterIndex)));
                    if (code == 0 && afterIndex >= 0 && IsShrunk(after, afterIndex, strip))
                    {
                        return null;
                    }

                    Restore();
                }

                return "Ovládač grafiky režim prijal, ale obraz neumiestnil nad pás podľa požiadavky. " +
                    "Podrobnosti sú v SafeScreen.log.";
            }
            catch (Exception exception)
            {
                SafeScreenLog.Write("Zmenšenie zlyhalo: " + exception);
                return "Zmenšenie zlyhalo: " + exception.Message;
            }
        }

        private static int Validate(PathInfo[] paths, ModeInfo[] modes, string label)
        {
            int code = SetDisplayConfig(
                (uint)paths.Length,
                paths,
                (uint)modes.Length,
                modes,
                SetUseSuppliedDisplayConfig | SetVirtualModeAware | SetValidate);
            SafeScreenLog.Write("SDC_VALIDATE [" + label + "]: kód " + code + ".");
            return code;
        }

        // Len overenia do logu, keď nič neprešlo: ukážu, čo presne ovládač odmieta
        // (samotné rozlíšenie plochy, umiestnenie nahor, alebo už nezmenenú konfiguráciu).
        private static void LogDiagnostics(DisplayState state, int index, int strip)
        {
            Validate(state.Paths, state.Modes, "diagnostika: nezmenená konfigurácia");

            int target = TargetIndex(state.Paths[index], state.Modes);
            int height = (int)state.Modes[target].targetActiveHeight;
            uint[] scalings = new uint[] { 0, 5, 2, 3 };
            int variant;
            for (variant = 0; variant < scalings.Length; variant++)
            {
                // Menšia plocha v strede signálu: je povolené samotné rozlíšenie plochy?
                PathInfo[] paths = (PathInfo[])state.Paths.Clone();
                ModeInfo[] modes = (ModeInfo[])state.Modes.Clone();
                Shrink(ref paths, ref modes, index, strip, scalings[variant]);
                int desktop = DesktopIndex(paths[index], modes);
                modes[desktop].imageRegion.Top = strip / 2;
                modes[desktop].imageRegion.Bottom = strip / 2 + height - strip;
                Validate(paths, modes, "diagnostika: menšia plocha v strede, mierka " + scalings[variant]);

                // Menšia plocha roztiahnutá na celý signál.
                modes[desktop].imageRegion.Top = 0;
                modes[desktop].imageRegion.Bottom = height;
                Validate(paths, modes, "diagnostika: menšia plocha roztiahnutá, mierka " + scalings[variant]);

                // Plocha v plnom rozlíšení stlačená nad pás.
                paths = (PathInfo[])state.Paths.Clone();
                modes = (ModeInfo[])state.Modes.Clone();
                Shrink(ref paths, ref modes, index, strip, scalings[variant]);
                desktop = DesktopIndex(paths[index], modes);
                modes[SourceIndex(paths[index], modes)].sourceHeight = (uint)height;
                modes[desktop].imageClip.Bottom = height;
                Validate(paths, modes, "diagnostika: plná plocha stlačená nad pás, mierka " + scalings[variant]);
            }
        }

        // Vráti poslednú konfiguráciu uloženú vo Windows pre pripojené monitory.
        // Zmenšenie sa tam nikdy neukladá, takže toto je vždy pôvodný obraz.
        internal static void Restore()
        {
            try
            {
                int code = SetDisplayConfig(0, null, 0, null, SetApply | SetUseDatabaseCurrent);
                SafeScreenLog.Write("Pôvodný obraz obnovený, kód " + code + ".");
            }
            catch (Exception exception)
            {
                SafeScreenLog.Write("Obnovenie pôvodného obrazu zlyhalo: " + exception.Message);
            }
        }

        // Upraví polia tak, aby cesta index mala plochu nižšiu o strip a zarovnanú nahor.
        // Ostatné cesty a režimy sa nemenia. Vráti null, alebo dôvod, prečo to nejde.
        // scaling 0 ponechá mierku cesty tak, ako ju vrátil Windows.
        internal static string Shrink(
            ref PathInfo[] paths,
            ref ModeInfo[] modes,
            int index,
            int strip,
            uint scaling)
        {
            PathInfo path = paths[index];
            if ((path.flags & PathSupportVirtualMode) == 0)
            {
                return "Ovládač grafiky na tomto výstupe nepodporuje virtuálne režimy Windows, " +
                    "takže obraz sa nedá asymetricky zmenšiť.";
            }

            if (path.targetInfo.rotation != RotationIdentity)
            {
                // ponytail: len neotočený monitor; pre otočený treba prepočítať pás na inú hranu.
                return "Monitor je otočený. Zmenšenie je podporované len bez otočenia.";
            }

            int other;
            for (other = 0; other < paths.Length; other++)
            {
                if (other != index &&
                    paths[other].sourceInfo.id == path.sourceInfo.id &&
                    paths[other].sourceInfo.adapterId.LowPart == path.sourceInfo.adapterId.LowPart &&
                    paths[other].sourceInfo.adapterId.HighPart == path.sourceInfo.adapterId.HighPart)
                {
                    return "Monitor duplikuje obraz iného monitora. Zmenšenie by zasiahlo aj ten druhý.";
                }
            }

            int source = SourceIndex(path, modes);
            int target = TargetIndex(path, modes);
            if (source < 0 || target < 0)
            {
                return "Windows nevrátil aktuálny režim monitora.";
            }

            int width = (int)modes[target].targetActiveWidth;
            int height = (int)modes[target].targetActiveHeight;
            int visible = height - strip;
            if (strip < 1 || visible < SafeScreenSettings.MinimumVisibleHeight)
            {
                return "Výška pásu musí byť 1 až " +
                    Math.Max(1, height - SafeScreenSettings.MinimumVisibleHeight) + " px.";
            }

            int desktop = DesktopIndex(path, modes);
            if (desktop < 0)
            {
                Array.Resize(ref modes, modes.Length + 1);
                desktop = modes.Length - 1;
                modes[desktop].infoType = ModeTypeDesktopImage;
                modes[desktop].id = path.targetInfo.id;
                modes[desktop].adapterId = path.targetInfo.adapterId;
                paths[index].targetInfo.modeInfoIdx = ((uint)target << 16) | (uint)desktop;
            }

            modes[source].sourceWidth = (uint)width;
            modes[source].sourceHeight = (uint)visible;
            modes[desktop].pathSourceWidth = width;
            modes[desktop].pathSourceHeight = height;
            modes[desktop].imageRegion = MakeRect(width, visible);
            modes[desktop].imageClip = MakeRect(width, visible);
            if (scaling != 0)
            {
                paths[index].targetInfo.scaling = scaling;
            }

            return null;
        }

        internal static bool IsShrunk(DisplayState state, int index, int strip)
        {
            int source = SourceIndex(state.Paths[index], state.Modes);
            int target = TargetIndex(state.Paths[index], state.Modes);
            if (source < 0 || target < 0 || !LooksShrunk(state, index))
            {
                return false;
            }

            ModeInfo desktop = state.Modes[DesktopIndex(state.Paths[index], state.Modes)];
            int width = (int)state.Modes[target].targetActiveWidth;
            int height = (int)state.Modes[target].targetActiveHeight;
            return
                state.Modes[source].sourceWidth == width &&
                state.Modes[source].sourceHeight == height - strip &&
                desktop.pathSourceWidth == width &&
                desktop.pathSourceHeight == height &&
                desktop.imageRegion.Bottom == height - strip;
        }

        // Plocha je zarovnaná nahor a nesiaha po spodok signálu. Windows sám takto
        // nezarovnáva (centruje), takže to je stopa po zmenšení týmto programom.
        internal static bool LooksShrunk(DisplayState state, int index)
        {
            int desktopIndex = DesktopIndex(state.Paths[index], state.Modes);
            if (desktopIndex < 0)
            {
                return false;
            }

            ModeInfo desktop = state.Modes[desktopIndex];
            return
                desktop.imageRegion.Left == 0 &&
                desktop.imageRegion.Top == 0 &&
                desktop.imageRegion.Right == desktop.pathSourceWidth &&
                desktop.imageRegion.Bottom < desktop.pathSourceHeight;
        }

        internal static bool AnyLooksShrunk(DisplayState state)
        {
            int index;
            for (index = 0; index < state.Paths.Length; index++)
            {
                if (LooksShrunk(state, index))
                {
                    return true;
                }
            }

            return false;
        }

        // Obdĺžnik monitora na virtuálnej ploche (fyzické pixely).
        internal static Rectangle Bounds(DisplayState state, int index)
        {
            int source = SourceIndex(state.Paths[index], state.Modes);
            if (source < 0)
            {
                return Rectangle.Empty;
            }

            ModeInfo mode = state.Modes[source];
            return new Rectangle(
                mode.sourceX,
                mode.sourceY,
                (int)mode.sourceWidth,
                (int)mode.sourceHeight);
        }

        // Rozlíšenie signálu, ktorý monitor dostáva; zmenšením sa nemení.
        internal static Size SignalSize(DisplayState state, int index)
        {
            int target = TargetIndex(state.Paths[index], state.Modes);
            return target < 0
                ? Bounds(state, index).Size
                : new Size(
                    (int)state.Modes[target].targetActiveWidth,
                    (int)state.Modes[target].targetActiveHeight);
        }

        private static string Describe(DisplayState state, int index)
        {
            PathInfo path = state.Paths[index];
            int desktopIndex = DesktopIndex(path, state.Modes);
            string image = "bez desktop image";
            if (desktopIndex >= 0)
            {
                ModeInfo desktop = state.Modes[desktopIndex];
                image = string.Format(
                    "povrch {0}x{1}, oblasť {2},{3}-{4},{5}",
                    desktop.pathSourceWidth,
                    desktop.pathSourceHeight,
                    desktop.imageRegion.Left,
                    desktop.imageRegion.Top,
                    desktop.imageRegion.Right,
                    desktop.imageRegion.Bottom);
            }

            return string.Format(
                "{0}; cesta {1}; príznaky 0x{2:X}; indexy 0x{7:X}/0x{8:X} z {9}; plocha {3}; " +
                "signál {4}; mierka {5}; otočenie {10}; {6}",
                state.Monitors[index].Name,
                state.Monitors[index].DevicePath,
                path.flags,
                Bounds(state, index),
                SignalSize(state, index),
                path.targetInfo.scaling,
                image,
                path.sourceInfo.modeInfoIdx,
                path.targetInfo.modeInfoIdx,
                state.Modes.Length,
                path.targetInfo.rotation);
        }

        private static NativeMethods.Rect MakeRect(int width, int height)
        {
            NativeMethods.Rect rect = new NativeMethods.Rect();
            rect.Right = width;
            rect.Bottom = height;
            return rect;
        }

        private static int SourceIndex(PathInfo path, ModeInfo[] modes)
        {
            bool virtualMode = (path.flags & PathSupportVirtualMode) != 0;
            return CheckedIndex(
                virtualMode ? path.sourceInfo.modeInfoIdx >> 16 : path.sourceInfo.modeInfoIdx,
                modes,
                ModeTypeSource);
        }

        private static int TargetIndex(PathInfo path, ModeInfo[] modes)
        {
            bool virtualMode = (path.flags & PathSupportVirtualMode) != 0;
            return CheckedIndex(
                virtualMode ? path.targetInfo.modeInfoIdx >> 16 : path.targetInfo.modeInfoIdx,
                modes,
                ModeTypeTarget);
        }

        private static int DesktopIndex(PathInfo path, ModeInfo[] modes)
        {
            bool virtualMode = (path.flags & PathSupportVirtualMode) != 0;
            return virtualMode
                ? CheckedIndex(path.targetInfo.modeInfoIdx & 0xFFFF, modes, ModeTypeDesktopImage)
                : -1;
        }

        // Neplatné indexy (0xFFFF, 0xFFFFFFFF) aj nesprávny typ záznamu dávajú -1.
        private static int CheckedIndex(uint index, ModeInfo[] modes, uint expectedType)
        {
            return index < modes.Length && modes[index].infoType == expectedType ? (int)index : -1;
        }

        private static MonitorIdentity ReadIdentity(PathInfo path)
        {
            MonitorIdentity identity = new MonitorIdentity();
            TargetDeviceName name = new TargetDeviceName();
            name.header.type = DeviceInfoGetTargetName;
            name.header.size = (uint)Marshal.SizeOf(typeof(TargetDeviceName));
            name.header.adapterId = path.targetInfo.adapterId;
            name.header.id = path.targetInfo.id;
            if (DisplayConfigGetDeviceInfo(ref name) == 0)
            {
                identity.DevicePath = name.monitorDevicePath ?? "";
                identity.Name = name.monitorFriendlyDeviceName ?? "";
                identity.EdidValid = (name.flags & TargetNameEdidIdsValid) != 0;
                identity.Manufacturer = name.edidManufactureId;
                identity.Product = name.edidProductCodeId;
                identity.Serial = ReadEdidSerial(identity.DevicePath);
            }

            // Cesta má tvar \\?\DISPLAY#AOC2401#5&1a2b3c&0&UID4352#{guid}; druhá časť je model z EDID.
            string[] parts = identity.DevicePath.Split('#');
            if (identity.Name.Length == 0)
            {
                identity.Name = parts.Length > 1 ? parts[1] : "Monitor";
            }
            else if (parts.Length > 1 &&
                identity.Name.IndexOf(parts[1], StringComparison.OrdinalIgnoreCase) < 0)
            {
                identity.Name += " (" + parts[1] + ")";
            }

            return identity;
        }

        // Sériové číslo z EDID (bajty 12–15), ktoré Windows drží v registri pri zariadení.
        private static long ReadEdidSerial(string devicePath)
        {
            try
            {
                string[] parts = devicePath.Split('#');
                if (parts.Length < 3)
                {
                    return 0;
                }

                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Enum\DISPLAY\" + parts[1] + @"\" + parts[2] +
                    @"\Device Parameters"))
                {
                    byte[] edid = key == null ? null : key.GetValue("EDID") as byte[];
                    return edid == null || edid.Length < 16 ? 0 : BitConverter.ToUInt32(edid, 12);
                }
            }
            catch (Exception)
            {
                return 0;
            }
        }
    }

    // Náhradný režim: priehľadný AppBar na spodku vybraného monitora. Posúva len okná.
    internal sealed class EdgeBar : Form
    {
        private const int WindowStyleExToolWindow = 0x00000080;
        private const int WindowStyleExNoActivate = 0x08000000;
        private const int WindowMessageMouseActivate = 0x0021;
        private const int MouseActivateNoActivate = 3;

        private readonly uint callbackMessage;
        private readonly uint taskbarCreatedMessage;
        private readonly Action changed;

        internal EdgeBar(uint callbackMessage, uint taskbarCreatedMessage, Action changed)
        {
            this.callbackMessage = callbackMessage;
            this.taskbarCreatedMessage = taskbarCreatedMessage;
            this.changed = changed;

            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.Black;
            FormBorderStyle = FormBorderStyle.None;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Text = "AWAKE SafeScreen";
        }

        internal int Thickness { get; set; }

        internal bool Registered { get; set; }

        internal uint CallbackMessage
        {
            get { return callbackMessage; }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= WindowStyleExToolWindow | WindowStyleExNoActivate;
                return parameters;
            }
        }

        internal void ApplyBounds(Rectangle rectangle)
        {
            NativeMethods.SetWindowPos(
                Handle,
                NativeMethods.WindowTopMost,
                rectangle.Left,
                rectangle.Top,
                rectangle.Width,
                rectangle.Height,
                NativeMethods.SetWindowPosNoActivate | NativeMethods.SetWindowPosShowWindow);
        }

        protected override void WndProc(ref Message message)
        {
            if ((uint)message.Msg == callbackMessage)
            {
                changed();
                return;
            }

            if ((uint)message.Msg == taskbarCreatedMessage)
            {
                // Explorer sa reštartoval a registráciu AppBaru zabudol.
                Registered = false;
                changed();
                return;
            }

            if (message.Msg == WindowMessageMouseActivate)
            {
                message.Result = new IntPtr(MouseActivateNoActivate);
                return;
            }

            base.WndProc(ref message);
        }
    }

    internal static class NativeMethods
    {
        private const uint AppBarMessageNew = 0x00000000;
        private const uint AppBarMessageRemove = 0x00000001;
        private const uint AppBarMessageQueryPosition = 0x00000002;
        private const uint AppBarMessageSetPosition = 0x00000003;
        private const uint AppBarEdgeBottom = 3;

        internal static readonly IntPtr WindowTopMost = new IntPtr(-1);
        internal const uint SetWindowPosNoActivate = 0x0010;
        internal const uint SetWindowPosShowWindow = 0x0040;

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect
        {
            internal int Left;
            internal int Top;
            internal int Right;
            internal int Bottom;

            internal Rectangle ToRectangle()
            {
                return Rectangle.FromLTRB(Left, Top, Right, Bottom);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct AppBarData
        {
            internal uint cbSize;
            internal IntPtr hWnd;
            internal uint uCallbackMessage;
            internal uint uEdge;
            internal Rect rc;
            internal IntPtr lParam;
        }

        [DllImport("shell32.dll", SetLastError = true)]
        private static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern uint RegisterWindowMessage(string messageName);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool SetWindowPos(
            IntPtr window,
            IntPtr insertAfter,
            int x,
            int y,
            int width,
            int height,
            uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        internal static void TryEnablePerMonitorDpiAwareness()
        {
            try
            {
                SetProcessDpiAwarenessContext(new IntPtr(-4));
            }
            catch (EntryPointNotFoundException)
            {
                // Windows 10 a 11 toto API majú; záložným riešením je manifest.
            }
        }

        internal static void UnregisterAppBar(EdgeBar bar)
        {
            if (bar.Registered && bar.IsHandleCreated)
            {
                AppBarData data = CreateAppBarData(bar);
                SHAppBarMessage(AppBarMessageRemove, ref data);
            }

            bar.Registered = false;
        }

        internal static void PositionAppBar(EdgeBar bar, Rectangle monitor)
        {
            AppBarData data = CreateAppBarData(bar);
            if (!bar.Registered)
            {
                bar.Registered = SHAppBarMessage(AppBarMessageNew, ref data) != UIntPtr.Zero;
                if (!bar.Registered)
                {
                    SafeScreenLog.Write("ABM_NEW zlyhalo.");
                    return;
                }
            }

            data.rc.Left = monitor.Left;
            data.rc.Top = monitor.Top;
            data.rc.Right = monitor.Right;
            data.rc.Bottom = monitor.Bottom;
            SHAppBarMessage(AppBarMessageQueryPosition, ref data);
            data.rc.Top = Math.Min(data.rc.Bottom - 1, monitor.Bottom - bar.Thickness);
            SHAppBarMessage(AppBarMessageSetPosition, ref data);
            bar.ApplyBounds(data.rc.ToRectangle());
        }

        internal static bool IsWorkAreaSafe(Rectangle monitor, int strip)
        {
            return Screen.FromRectangle(monitor).WorkingArea.Bottom <= monitor.Bottom - strip;
        }

        private static AppBarData CreateAppBarData(EdgeBar bar)
        {
            AppBarData data = new AppBarData();
            data.cbSize = (uint)Marshal.SizeOf(typeof(AppBarData));
            data.hWnd = bar.Handle;
            data.uCallbackMessage = bar.CallbackMessage;
            data.uEdge = AppBarEdgeBottom;
            return data;
        }
    }

    // SafeScreen.exe --selftest: kontrola logiky, ktorá nepotrebuje Windows ani monitor.
    // Výsledok ide do SafeScreen.log a do návratového kódu (0 = v poriadku).
    internal static class SelfTest
    {
        private static int failures;

        internal static int Run()
        {
            failures = 0;
            CheckLayouts();
            CheckMonitorMatching();
            CheckShrink();
            string summary = failures == 0
                ? "Selftest: všetko v poriadku."
                : "Selftest: počet chýb " + failures + ".";
            Console.WriteLine(summary);
            SafeScreenLog.Write(summary);
            return failures == 0 ? 0 : 1;
        }

        private static void Check(bool condition, string what)
        {
            if (!condition)
            {
                failures++;
                Console.WriteLine("CHYBA: " + what);
                SafeScreenLog.Write("Selftest CHYBA: " + what);
            }
        }

        private static void CheckLayouts()
        {
            Check(Marshal.SizeOf(typeof(DisplayConfig.PathInfo)) == 72, "veľkosť DISPLAYCONFIG_PATH_INFO");
            Check(Marshal.SizeOf(typeof(DisplayConfig.ModeInfo)) == 64, "veľkosť DISPLAYCONFIG_MODE_INFO");
            Check(
                Marshal.SizeOf(typeof(DisplayConfig.TargetDeviceName)) == 420,
                "veľkosť DISPLAYCONFIG_TARGET_DEVICE_NAME");
        }

        private static MonitorIdentity Monitor(string model, string port, int product, long serial)
        {
            MonitorIdentity monitor = new MonitorIdentity();
            monitor.DevicePath = @"\\?\DISPLAY#" + model + "#5&abc&0&" + port + "#{e6f07b5f}";
            monitor.Name = model;
            monitor.EdidValid = true;
            monitor.Manufacturer = model.StartsWith("AOC") ? 0xE305 : 0xAC10;
            monitor.Product = product;
            monitor.Serial = serial;
            return monitor;
        }

        private static void CheckMonitorMatching()
        {
            MonitorIdentity saved = Monitor("AOC2401", "UID4352", 0x2401, 777);
            MonitorIdentity dell = Monitor("DELA0C1", "UID4353", 0xA0C1, 5);
            List<MonitorIdentity> connected = new List<MonitorIdentity>();

            connected.Add(dell);
            connected.Add(Monitor("AOC2401", "UID4352", 0x2401, 777));
            Check(MonitorIdentity.FindMatch(saved, connected) == 1, "AOC na pôvodnom porte");

            connected[1] = Monitor("AOC2401", "UID4358", 0x2401, 777);
            Check(MonitorIdentity.FindMatch(saved, connected) == 1, "AOC na inom porte");

            connected[1] = Monitor("BNQ7F5C", "UID4352", 0x7F5C, 9);
            Check(MonitorIdentity.FindMatch(saved, connected) == -1, "iný monitor na porte AOC");

            connected[1] = Monitor("AOC2401", "UID4352", 0x2401, 888);
            Check(MonitorIdentity.FindMatch(saved, connected) == -1, "iný kus rovnakého modelu na porte AOC");

            connected[1] = Monitor("AOC2401", "UID4352", 0x2401, 0);
            Check(MonitorIdentity.FindMatch(saved, connected) == 1, "AOC bez prečítaného sériového čísla");

            connected.RemoveAt(1);
            Check(MonitorIdentity.FindMatch(saved, connected) == -1, "AOC odpojený");
            Check(MonitorIdentity.FindMatch(null, connected) == -1, "nič nenastavené");

            MonitorIdentity unnumbered = Monitor("AOC2401", "UID4352", 0x2401, 0);
            connected.Add(Monitor("AOC2401", "UID4360", 0x2401, 0));
            connected.Add(Monitor("AOC2401", "UID4352", 0x2401, 0));
            Check(MonitorIdentity.FindMatch(unnumbered, connected) == 2, "dva rovnaké AOC: rozhoduje port");
            connected[2] = Monitor("AOC2401", "UID4361", 0x2401, 0);
            Check(MonitorIdentity.FindMatch(unnumbered, connected) == -1, "dva rovnaké AOC na cudzích portoch");

            MonitorIdentity pathOnly = Monitor("AOC2401", "UID4352", 0x2401, 0);
            pathOnly.EdidValid = false;
            Check(MonitorIdentity.FindMatch(pathOnly, connected) == -1, "bez EDID: iná cesta");
            connected[2] = Monitor("AOC2401", "UID4352", 0x2401, 0);
            Check(MonitorIdentity.FindMatch(pathOnly, connected) == 2, "bez EDID: rovnaká cesta");
        }

        // Dell 2560x1440 na (0,0) a AOC 1920x1080 napravo od neho, oba s virtuálnymi režimami.
        private static DisplayState CreateState(bool withDesktopImage)
        {
            DisplayState state = new DisplayState();
            state.Paths = new DisplayConfig.PathInfo[2];
            state.Modes = new DisplayConfig.ModeInfo[withDesktopImage ? 6 : 5];
            int[] widths = new int[] { 2560, 1920 };
            int[] heights = new int[] { 1440, 1080 };
            int monitor;
            for (monitor = 0; monitor < 2; monitor++)
            {
                int first = monitor * 3;
                bool hasImage = monitor == 0 || withDesktopImage;
                int source = first;
                int target = first + 1;
                int image = hasImage ? first + 2 : 0xFFFF;

                state.Paths[monitor].flags =
                    DisplayConfig.PathActive | DisplayConfig.PathSupportVirtualMode;
                state.Paths[monitor].sourceInfo.adapterId.LowPart = 1;
                state.Paths[monitor].sourceInfo.id = (uint)monitor;
                state.Paths[monitor].sourceInfo.modeInfoIdx = ((uint)source << 16) | 0xFFFF;
                state.Paths[monitor].targetInfo.adapterId.LowPart = 1;
                state.Paths[monitor].targetInfo.id = (uint)(100 + monitor);
                state.Paths[monitor].targetInfo.modeInfoIdx = ((uint)target << 16) | (uint)image;
                state.Paths[monitor].targetInfo.rotation = 1;
                state.Paths[monitor].targetInfo.scaling = 1;

                state.Modes[source].infoType = DisplayConfig.ModeTypeSource;
                state.Modes[source].id = (uint)monitor;
                state.Modes[source].sourceWidth = (uint)widths[monitor];
                state.Modes[source].sourceHeight = (uint)heights[monitor];
                state.Modes[source].sourceX = monitor == 0 ? 0 : 2560;

                state.Modes[target].infoType = DisplayConfig.ModeTypeTarget;
                state.Modes[target].id = (uint)(100 + monitor);
                state.Modes[target].targetActiveWidth = (uint)widths[monitor];
                state.Modes[target].targetActiveHeight = (uint)heights[monitor];

                if (hasImage)
                {
                    state.Modes[image].infoType = DisplayConfig.ModeTypeDesktopImage;
                    state.Modes[image].id = (uint)(100 + monitor);
                    state.Modes[image].pathSourceWidth = widths[monitor];
                    state.Modes[image].pathSourceHeight = heights[monitor];
                    state.Modes[image].imageRegion.Right = widths[monitor];
                    state.Modes[image].imageRegion.Bottom = heights[monitor];
                    state.Modes[image].imageClip = state.Modes[image].imageRegion;
                }

                state.Monitors.Add(new MonitorIdentity());
            }

            return state;
        }

        private static void CheckShrink()
        {
            int variant;
            for (variant = 0; variant < 2; variant++)
            {
                string label = variant == 0 ? " (s desktop image)" : " (bez desktop image)";
                DisplayState state = CreateState(variant == 0);
                DisplayState original = CreateState(variant == 0);
                Check(!DisplayConfig.IsShrunk(state, 1, 110), "pred zmenou nie je zmenšené" + label);
                Check(!DisplayConfig.AnyLooksShrunk(state), "pred zmenou nič nevyzerá zmenšené" + label);
                Check(
                    DisplayConfig.Bounds(state, 1) == new Rectangle(2560, 0, 1920, 1080),
                    "obdĺžnik AOC" + label);

                Check(
                    DisplayConfig.Shrink(ref state.Paths, ref state.Modes, 1, 110, 0) == null,
                    "zmenšenie prijaté" + label);
                Check(state.Modes.Length == 6, "počet režimov" + label);
                Check(state.Paths[1].targetInfo.scaling == 1, "mierka 0 ponechá pôvodnú" + label);
                Check(DisplayConfig.IsShrunk(state, 1, 110), "po zmene je zmenšené o 110" + label);
                Check(!DisplayConfig.IsShrunk(state, 1, 120), "iná výška pásu sa nezhoduje" + label);
                Check(
                    DisplayConfig.Bounds(state, 1) == new Rectangle(2560, 0, 1920, 970),
                    "plocha 1920x970 s nezmeneným horným okrajom" + label);
                Check(
                    DisplayConfig.SignalSize(state, 1) == new Size(1920, 1080),
                    "signál monitora nezmenený" + label);
                DisplayConfig.ModeInfo image = state.Modes[5];
                Check(
                    image.infoType == DisplayConfig.ModeTypeDesktopImage && image.id == 101 &&
                    image.pathSourceHeight == 1080 && image.imageRegion.Top == 0 &&
                    image.imageRegion.Bottom == 970 && image.imageClip.Bottom == 970,
                    "desktop image hore, pás dole" + label);

                // Druhý monitor sa nesmie zmeniť ani o bit.
                Check(!DisplayConfig.LooksShrunk(state, 0), "Dell nevyzerá zmenšený" + label);
                Check(
                    DisplayConfig.Bounds(state, 0) == DisplayConfig.Bounds(original, 0) &&
                    DisplayConfig.SignalSize(state, 0) == DisplayConfig.SignalSize(original, 0) &&
                    state.Paths[0].targetInfo.modeInfoIdx == original.Paths[0].targetInfo.modeInfoIdx &&
                    state.Paths[0].sourceInfo.modeInfoIdx == original.Paths[0].sourceInfo.modeInfoIdx &&
                    state.Modes[2].imageRegion.Bottom == 1440,
                    "Dell nedotknutý" + label);
            }

            DisplayState rejected = CreateState(true);
            Check(
                DisplayConfig.Shrink(ref rejected.Paths, ref rejected.Modes, 1, 700, 0) != null,
                "príliš vysoký pás odmietnutý");
            Check(
                DisplayConfig.Bounds(rejected, 1).Height == 1080,
                "po odmietnutí zostáva konfigurácia nezmenená");

            rejected.Paths[1].flags = DisplayConfig.PathActive;
            rejected.Paths[1].sourceInfo.modeInfoIdx = 3;
            rejected.Paths[1].targetInfo.modeInfoIdx = 4;
            Check(
                DisplayConfig.Shrink(ref rejected.Paths, ref rejected.Modes, 1, 110, 0) != null,
                "výstup bez virtuálnych režimov odmietnutý");
            Check(
                DisplayConfig.Bounds(rejected, 1).Height == 1080,
                "bez virtuálnych režimov zostáva obraz nezmenený");

            DisplayState cloned = CreateState(true);
            cloned.Paths[1].sourceInfo.id = cloned.Paths[0].sourceInfo.id;
            Check(
                DisplayConfig.Shrink(ref cloned.Paths, ref cloned.Modes, 1, 110, 0) != null,
                "duplikovaný monitor odmietnutý");

            DisplayState rotated = CreateState(true);
            rotated.Paths[1].targetInfo.rotation = 2;
            Check(
                DisplayConfig.Shrink(ref rotated.Paths, ref rotated.Modes, 1, 110, 0) != null,
                "otočený monitor odmietnutý");
        }
    }

    internal static class SafeScreenLog
    {
        private static readonly object Gate = new object();

        internal static void Write(string message)
        {
            try
            {
                lock (Gate)
                {
                    string path = Path.Combine(
                        AppDomain.CurrentDomain.BaseDirectory,
                        "SafeScreen.log");
                    File.AppendAllText(
                        path,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message +
                        Environment.NewLine);
                }
            }
            catch
            {
                // Ochrana obrazovky nesmie zlyhať len preto, že sa nedá zapísať diagnostický log.
            }
        }
    }
}
