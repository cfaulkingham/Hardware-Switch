using System;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using System.Diagnostics;
using System.Text;

namespace HardwareToggle
{
    public class HardwareDevice
    {
        public string Name { get; set; }
        public string DeviceId { get; set; }
        public string ClassGuid { get; set; }
        public bool IsEnabled { get; set; }

        public override string ToString() => Name;
    }

    public class DeviceManager
    {
        // ── SetupAPI imports ──────────────────────────────────────────────────

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern IntPtr SetupDiGetClassDevs(
            ref Guid ClassGuid,
            IntPtr Enumerator,
            IntPtr hwndParent,
            uint Flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInfo(
            IntPtr DeviceInfoSet,
            uint MemberIndex,
            ref SP_DEVINFO_DATA DeviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern bool SetupDiGetDeviceRegistryProperty(
            IntPtr DeviceInfoSet,
            ref SP_DEVINFO_DATA DeviceInfoData,
            uint Property,
            out uint PropertyRegDataType,
            IntPtr PropertyBuffer,
            uint PropertyBufferSize,
            out uint RequiredSize);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern bool SetupDiGetDeviceInstanceId(
            IntPtr DeviceInfoSet,
            ref SP_DEVINFO_DATA DeviceInfoData,
            StringBuilder DeviceInstanceId,
            uint DeviceInstanceIdSize,
            out uint RequiredSize);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern bool SetupDiSetClassInstallParams(
            IntPtr DeviceInfoSet,
            ref SP_DEVINFO_DATA DeviceInfoData,
            ref SP_PROPCHANGE_PARAMS ClassInstallParams,
            int ClassInstallParamsSize);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern bool SetupDiCallClassInstaller(
            uint InstallFunction,
            IntPtr DeviceInfoSet,
            ref SP_DEVINFO_DATA DeviceInfoData);

        // ── Structs ───────────────────────────────────────────────────────────

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVINFO_DATA
        {
            public uint cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_PROPCHANGE_PARAMS
        {
            public SP_CLASSINSTALL_HEADER ClassInstallHeader;
            public uint StateChange;
            public uint Scope;
            public uint HwProfile;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_CLASSINSTALL_HEADER
        {
            public uint cbSize;
            public uint InstallFunction;
        }

        // ── Constants ─────────────────────────────────────────────────────────

        private const uint DIGCF_PRESENT = 0x00000002;
        private const uint DIGCF_ALLCLASSES = 0x00000004;
        private const uint SPDRP_FRIENDLYNAME = 0x0000000C;
        private const uint SPDRP_DEVICEDESC = 0x00000000;
        private const uint SPDRP_CONFIGFLAGS = 0x0000000A;
        private const uint CONFIGFLAG_DISABLED = 0x00000001;
        private const uint DIF_PROPERTYCHANGE = 0x00000012;
        private const uint DICS_ENABLE = 0x00000001;
        private const uint DICS_DISABLE = 0x00000002;
        private const uint DICS_FLAG_GLOBAL = 0x00000001;

        // ── Helpers ───────────────────────────────────────────────────────────

        private static string GetDeviceProperty(IntPtr deviceInfoSet,
            ref SP_DEVINFO_DATA deviceInfoData, uint property)
        {
            SetupDiGetDeviceRegistryProperty(deviceInfoSet, ref deviceInfoData,
                property, out _, IntPtr.Zero, 0, out uint requiredSize);

            if (requiredSize == 0) return null;

            IntPtr buffer = Marshal.AllocHGlobal((int)requiredSize);
            try
            {
                if (SetupDiGetDeviceRegistryProperty(deviceInfoSet, ref deviceInfoData,
                    property, out _, buffer, requiredSize, out _))
                {
                    return Marshal.PtrToStringAuto(buffer)?.Trim();
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
            return null;
        }

        private static string GetDeviceInstanceId(IntPtr deviceInfoSet,
            ref SP_DEVINFO_DATA deviceInfoData)
        {
            var sb = new StringBuilder(512);
            if (SetupDiGetDeviceInstanceId(deviceInfoSet, ref deviceInfoData,
                sb, (uint)sb.Capacity, out _))
                return sb.ToString();
            return null;
        }

        private static bool GetDeviceEnabledStatus(IntPtr deviceInfoSet,
            ref SP_DEVINFO_DATA deviceInfoData)
        {
            SetupDiGetDeviceRegistryProperty(deviceInfoSet, ref deviceInfoData,
                SPDRP_CONFIGFLAGS, out _, IntPtr.Zero, 0, out uint requiredSize);

            if (requiredSize == 0) return true;

            IntPtr buffer = Marshal.AllocHGlobal((int)requiredSize);
            try
            {
                if (SetupDiGetDeviceRegistryProperty(deviceInfoSet, ref deviceInfoData,
                    SPDRP_CONFIGFLAGS, out _, buffer, requiredSize, out _))
                {
                    uint flags = (uint)Marshal.ReadInt32(buffer);
                    return (flags & CONFIGFLAG_DISABLED) == 0;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
            return true;
        }

        private static IntPtr OpenAllDevices()
        {
            Guid nullGuid = Guid.Empty;
            return SetupDiGetClassDevs(ref nullGuid, IntPtr.Zero, IntPtr.Zero,
                DIGCF_PRESENT | DIGCF_ALLCLASSES);
        }

        // ── Public API ────────────────────────────────────────────────────────

        public static List<HardwareDevice> GetAllDevices()
        {
            var devices = new List<HardwareDevice>();
            IntPtr deviceInfoSet = OpenAllDevices();

            if (deviceInfoSet == new IntPtr(-1))
            {
                MessageBox.Show("Failed to enumerate devices.", "Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return devices;
            }

            try
            {
                var deviceInfoData = new SP_DEVINFO_DATA();
                deviceInfoData.cbSize = (uint)Marshal.SizeOf(deviceInfoData);
                uint index = 0;

                while (SetupDiEnumDeviceInfo(deviceInfoSet, index, ref deviceInfoData))
                {
                    string name =
                        GetDeviceProperty(deviceInfoSet, ref deviceInfoData, SPDRP_FRIENDLYNAME) ??
                        GetDeviceProperty(deviceInfoSet, ref deviceInfoData, SPDRP_DEVICEDESC) ??
                        "Unknown Device";

                    string instanceId = GetDeviceInstanceId(deviceInfoSet, ref deviceInfoData);
                    bool isEnabled = GetDeviceEnabledStatus(deviceInfoSet, ref deviceInfoData);

                    if (!string.IsNullOrEmpty(instanceId))
                    {
                        devices.Add(new HardwareDevice
                        {
                            Name = name,
                            DeviceId = instanceId,
                            ClassGuid = deviceInfoData.ClassGuid.ToString(),
                            IsEnabled = isEnabled
                        });
                    }

                    index++;
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(deviceInfoSet);
            }

            return devices.OrderBy(d => d.Name).ToList();
        }

        public static bool GetDeviceStatus(string deviceId)
        {
            IntPtr deviceInfoSet = OpenAllDevices();
            if (deviceInfoSet == new IntPtr(-1)) return false;

            try
            {
                var deviceInfoData = new SP_DEVINFO_DATA();
                deviceInfoData.cbSize = (uint)Marshal.SizeOf(deviceInfoData);
                uint index = 0;

                while (SetupDiEnumDeviceInfo(deviceInfoSet, index, ref deviceInfoData))
                {
                    string id = GetDeviceInstanceId(deviceInfoSet, ref deviceInfoData);
                    if (string.Equals(id, deviceId, StringComparison.OrdinalIgnoreCase))
                        return GetDeviceEnabledStatus(deviceInfoSet, ref deviceInfoData);
                    index++;
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(deviceInfoSet);
            }

            return false;
        }

        public static bool ToggleDevice(string deviceId, bool enable)
        {
            try
            {
                string pnpUtilPath = GetPnpUtilPath();

                var psi = new ProcessStartInfo
                {
                    FileName = pnpUtilPath,
                    Arguments = enable
                                                ? $"/enable-device \"{deviceId}\""
                                                : $"/disable-device \"{deviceId}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using (var process = Process.Start(psi))
                {
                    process?.WaitForExit();
                    return process?.ExitCode == 0;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Error toggling device: {ex.Message}\n\nMake sure you run this application as Administrator.",
                    "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        private static string GetPnpUtilPath()
        {
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

            string system32Path = System.IO.Path.Combine(winDir, "System32", "pnputil.exe");
            if (System.IO.File.Exists(system32Path)) return system32Path;

            // Bypass WOW64 redirection for 32-bit processes
            string sysnativePath = System.IO.Path.Combine(winDir, "Sysnative", "pnputil.exe");
            if (System.IO.File.Exists(sysnativePath)) return sysnativePath;

            return "pnputil.exe";
        }
    }

    public class HotkeyManager
    {
        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;

        private readonly IntPtr _windowHandle;
        private readonly int _id = 1;

        public HotkeyManager(IntPtr windowHandle)
        {
            _windowHandle = windowHandle;
        }

        public bool Register(uint modifiers, Keys key) =>
            RegisterHotKey(_windowHandle, _id, modifiers, (uint)key);

        public void Unregister() =>
            UnregisterHotKey(_windowHandle, _id);

        public static string GetModifierString(uint modifiers)
        {
            var parts = new List<string>();
            if ((modifiers & MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((modifiers & MOD_ALT) != 0) parts.Add("Alt");
            if ((modifiers & MOD_SHIFT) != 0) parts.Add("Shift");
            if ((modifiers & MOD_WIN) != 0) parts.Add("Win");
            return string.Join("+", parts);
        }
    }

    public class HotkeyMessageWindow : NativeWindow, IDisposable
    {
        private const int WM_HOTKEY = 0x0312;
        public event EventHandler HotkeyPressed;

        public HotkeyMessageWindow()
        {
            CreateHandle(new CreateParams());
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
                HotkeyPressed?.Invoke(this, EventArgs.Empty);
            base.WndProc(ref m);
        }

        public void Dispose() => DestroyHandle();
    }

    public class PreferencesForm : Form
    {
        private CheckedListBox deviceListBox;
        private CheckBox enableHotkeyCheckBox;
        private ComboBox modifierComboBox;
        private ComboBox keyComboBox;
        private Button saveButton;
        private Button cancelButton;
        private Button refreshButton;
        private Button selectAllButton;
        private Button selectNoneButton;
        private Label statusLabel;
        private List<HardwareDevice> devices;
        private bool isLoadingSettings;
        private System.Threading.Timer statusUpdateTimer;

        public List<HardwareDevice> SelectedDevices { get; private set; }
        public bool UseHotkey { get; private set; }
        public uint HotkeyModifiers { get; private set; }
        public Keys HotkeyKey { get; private set; }

        public PreferencesForm(List<HardwareDevice> currentDevices,
            bool useHotkey, uint modifiers, Keys key)
        {
            InitializeComponents();
            LoadDevices();
            LoadCurrentSettings(currentDevices, useHotkey, modifiers, key);
        }

        private void InitializeComponents()
        {
            Text = "Hardware Toggle - Preferences";
            Size = new Size(620, 520);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(620, 520);

            var deviceLabel = new Label
            {
                Text = "Select Hardware Devices (check to toggle):",
                Location = new Point(20, 20),
                Size = new Size(560, 20)
            };

            deviceListBox = new CheckedListBox
            {
                Location = new Point(20, 45),
                Size = new Size(560, 210),
                CheckOnClick = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            deviceListBox.ItemCheck += DeviceListBox_ItemCheck;

            selectAllButton = new Button
            {
                Text = "Select All",
                Location = new Point(20, 262),
                Size = new Size(90, 25)
            };
            selectAllButton.Click += (s, e) => SetAllDevices(true);

            selectNoneButton = new Button
            {
                Text = "Select None",
                Location = new Point(118, 262),
                Size = new Size(90, 25)
            };
            selectNoneButton.Click += (s, e) => SetAllDevices(false);

            refreshButton = new Button
            {
                Text = "Refresh List",
                Location = new Point(216, 262),
                Size = new Size(90, 25)
            };
            refreshButton.Click += RefreshButton_Click;

            statusLabel = new Label
            {
                Location = new Point(20, 297),
                Size = new Size(560, 40),
                ForeColor = Color.Gray,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            enableHotkeyCheckBox = new CheckBox
            {
                Text = "Enable Hotkey",
                Location = new Point(20, 347),
                Size = new Size(120, 20)
            };
            enableHotkeyCheckBox.CheckedChanged += (s, e) => UpdateHotkeyControls();

            var modifierLabel = new Label
            {
                Text = "Modifier:",
                Location = new Point(40, 377),
                Size = new Size(75, 20)
            };

            modifierComboBox = new ComboBox
            {
                Location = new Point(118, 374),
                Size = new Size(130, 25),
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            modifierComboBox.Items.AddRange(new[]
                { "Ctrl", "Alt", "Shift", "Ctrl+Alt", "Ctrl+Shift", "Alt+Shift" });

            var keyLabel = new Label
            {
                Text = "Key:",
                Location = new Point(265, 377),
                Size = new Size(40, 20)
            };

            keyComboBox = new ComboBox
            {
                Location = new Point(305, 374),
                Size = new Size(160, 25),
                DropDownStyle = ComboBoxStyle.DropDownList
            };

            for (int i = (int)Keys.F1; i <= (int)Keys.F12; i++)
                keyComboBox.Items.Add(((Keys)i).ToString());
            for (char c = 'A'; c <= 'Z'; c++)
                keyComboBox.Items.Add(c.ToString());

            saveButton = new Button
            {
                Text = "Save",
                Location = new Point(390, 430),
                Size = new Size(90, 30),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right
            };
            saveButton.Click += SaveButton_Click;

            cancelButton = new Button
            {
                Text = "Cancel",
                Location = new Point(490, 430),
                Size = new Size(90, 30),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right
            };
            cancelButton.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

            Controls.AddRange(new Control[]
            {
                deviceLabel, deviceListBox, selectAllButton, selectNoneButton, refreshButton,
                statusLabel, enableHotkeyCheckBox, modifierLabel, modifierComboBox,
                keyLabel, keyComboBox, saveButton, cancelButton
            });
        }

        private void SetAllDevices(bool check)
        {
            isLoadingSettings = true;
            for (int i = 0; i < deviceListBox.Items.Count; i++)
                deviceListBox.SetItemChecked(i, check);
            isLoadingSettings = false;
            UpdateStatusLabel();
        }

        private void LoadDevices()
        {
            deviceListBox.Items.Clear();
            statusLabel.Text = "Loading devices...";
            statusLabel.ForeColor = Color.Gray;
            Cursor = Cursors.WaitCursor;
            Application.DoEvents();

            devices = DeviceManager.GetAllDevices();
            foreach (var device in devices)
                deviceListBox.Items.Add(device);

            Cursor = Cursors.Default;
            statusLabel.Text = $"Found {devices.Count} devices. Select devices to toggle.";
        }

        private void RefreshButton_Click(object sender, EventArgs e)
        {
            var previouslySelected = new HashSet<string>();
            foreach (int index in deviceListBox.CheckedIndices)
            {
                if (deviceListBox.Items[index] is HardwareDevice device)
                    previouslySelected.Add(device.DeviceId);
            }

            LoadDevices();

            isLoadingSettings = true;
            for (int i = 0; i < deviceListBox.Items.Count; i++)
            {
                if (deviceListBox.Items[i] is HardwareDevice device &&
                    previouslySelected.Contains(device.DeviceId))
                    deviceListBox.SetItemChecked(i, true);
            }
            isLoadingSettings = false;
            UpdateStatusLabel();
        }

        private void DeviceListBox_ItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (isLoadingSettings) return;

            statusUpdateTimer?.Dispose();
            statusUpdateTimer = new System.Threading.Timer(_ =>
            {
                if (IsHandleCreated && !IsDisposed)
                    BeginInvoke(new Action(UpdateStatusLabel));
            }, null, 200, System.Threading.Timeout.Infinite);
        }

        private void UpdateStatusLabel()
        {
            int count = deviceListBox.CheckedItems.Count;
            if (count == 0)
            {
                statusLabel.Text = "No devices selected. Select at least one device to toggle.";
                statusLabel.ForeColor = Color.Gray;
            }
            else
            {
                statusLabel.Text = $"{count} device(s) selected.";
                statusLabel.ForeColor = Color.Green;
            }
        }

        private void LoadCurrentSettings(List<HardwareDevice> currentDevices,
            bool useHotkey, uint modifiers, Keys key)
        {
            isLoadingSettings = true;

            if (currentDevices?.Count > 0)
            {
                var deviceIds = new HashSet<string>(currentDevices.Select(d => d.DeviceId));
                for (int i = 0; i < deviceListBox.Items.Count; i++)
                {
                    if (deviceListBox.Items[i] is HardwareDevice device &&
                        deviceIds.Contains(device.DeviceId))
                        deviceListBox.SetItemChecked(i, true);
                }
            }

            isLoadingSettings = false;

            enableHotkeyCheckBox.Checked = useHotkey;

            if ((modifiers & HotkeyManager.MOD_CONTROL) != 0 && (modifiers & HotkeyManager.MOD_ALT) != 0) modifierComboBox.SelectedIndex = 3;
            else if ((modifiers & HotkeyManager.MOD_CONTROL) != 0 && (modifiers & HotkeyManager.MOD_SHIFT) != 0) modifierComboBox.SelectedIndex = 4;
            else if ((modifiers & HotkeyManager.MOD_ALT) != 0 && (modifiers & HotkeyManager.MOD_SHIFT) != 0) modifierComboBox.SelectedIndex = 5;
            else if ((modifiers & HotkeyManager.MOD_CONTROL) != 0) modifierComboBox.SelectedIndex = 0;
            else if ((modifiers & HotkeyManager.MOD_ALT) != 0) modifierComboBox.SelectedIndex = 1;
            else if ((modifiers & HotkeyManager.MOD_SHIFT) != 0) modifierComboBox.SelectedIndex = 2;

            string keyString = key.ToString();
            for (int i = 0; i < keyComboBox.Items.Count; i++)
            {
                if (keyComboBox.Items[i].ToString() == keyString)
                {
                    keyComboBox.SelectedIndex = i;
                    break;
                }
            }

            UpdateHotkeyControls();
            UpdateStatusLabel();
        }

        private void UpdateHotkeyControls()
        {
            bool enabled = enableHotkeyCheckBox.Checked;
            modifierComboBox.Enabled = enabled;
            keyComboBox.Enabled = enabled;
        }

        private void SaveButton_Click(object sender, EventArgs e)
        {
            if (deviceListBox.CheckedItems.Count == 0)
            {
                MessageBox.Show("Please select at least one device.", "Validation Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (enableHotkeyCheckBox.Checked &&
                (modifierComboBox.SelectedIndex == -1 || keyComboBox.SelectedIndex == -1))
            {
                MessageBox.Show("Please configure the hotkey settings.", "Validation Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SelectedDevices = new List<HardwareDevice>();
            foreach (int index in deviceListBox.CheckedIndices)
            {
                if (deviceListBox.Items[index] is HardwareDevice device)
                    SelectedDevices.Add(device);
            }

            UseHotkey = enableHotkeyCheckBox.Checked;

            if (UseHotkey)
            {
                switch (modifierComboBox.SelectedIndex)
                {
                    case 0: HotkeyModifiers = HotkeyManager.MOD_CONTROL; break;
                    case 1: HotkeyModifiers = HotkeyManager.MOD_ALT; break;
                    case 2: HotkeyModifiers = HotkeyManager.MOD_SHIFT; break;
                    case 3: HotkeyModifiers = HotkeyManager.MOD_CONTROL | HotkeyManager.MOD_ALT; break;
                    case 4: HotkeyModifiers = HotkeyManager.MOD_CONTROL | HotkeyManager.MOD_SHIFT; break;
                    case 5: HotkeyModifiers = HotkeyManager.MOD_ALT | HotkeyManager.MOD_SHIFT; break;
                }

                HotkeyKey = (Keys)Enum.Parse(typeof(Keys), keyComboBox.SelectedItem.ToString());
            }

            SaveToRegistry();
            DialogResult = DialogResult.OK;
            Close();
        }

        private void SaveToRegistry()
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(@"Software\HardwareToggle"))
                {
                    key.SetValue("DeviceIds", string.Join("|", SelectedDevices.Select(d => d.DeviceId)));
                    key.SetValue("DeviceNames", string.Join("|", SelectedDevices.Select(d => d.Name)));
                    key.SetValue("UseHotkey", UseHotkey ? 1 : 0);
                    key.SetValue("HotkeyModifiers", HotkeyModifiers);
                    key.SetValue("HotkeyKey", (int)HotkeyKey);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error saving preferences: {ex.Message}", "Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                statusUpdateTimer?.Dispose();
            base.Dispose(disposing);
        }
    }

    public class HardwareToggleApp : ApplicationContext
    {
        private NotifyIcon trayIcon;
        private List<HardwareDevice> selectedDevices = new List<HardwareDevice>();
        private bool useHotkey;
        private uint hotkeyModifiers;
        private Keys hotkeyKey;
        private HotkeyMessageWindow hotkeyWindow;
        private HotkeyManager hotkeyManager;
        private System.Windows.Forms.Timer statusTimer;

        // Invisible form needed so BeginInvoke has a handle to marshal back to UI thread
        private Form _invokeForm;

        public HardwareToggleApp()
        {
            _invokeForm = new Form { ShowInTaskbar = false, WindowState = FormWindowState.Minimized };
            _invokeForm.Show();
            _invokeForm.Hide();

            LoadPreferences();
            InitializeTrayIcon();
            InitializeHotkey();
            InitializeStatusTimer();
        }

        private void LoadPreferences()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\HardwareToggle"))
                {
                    if (key == null) return;

                    string deviceIds = key.GetValue("DeviceIds") as string;
                    string deviceNames = key.GetValue("DeviceNames") as string;

                    if (!string.IsNullOrEmpty(deviceIds) && !string.IsNullOrEmpty(deviceNames))
                    {
                        var ids = deviceIds.Split('|');
                        var names = deviceNames.Split('|');

                        for (int i = 0; i < Math.Min(ids.Length, names.Length); i++)
                        {
                            selectedDevices.Add(new HardwareDevice
                            {
                                DeviceId = ids[i],
                                Name = names[i]
                            });
                        }
                    }

                    useHotkey = (int)key.GetValue("UseHotkey", 0) == 1;
                    hotkeyModifiers = (uint)(int)key.GetValue("HotkeyModifiers", 0);
                    hotkeyKey = (Keys)(int)key.GetValue("HotkeyKey", 0);
                }
            }
            catch { }
        }

        private void InitializeTrayIcon()
        {
            trayIcon = new NotifyIcon
            {
                Icon = SystemIcons.Application,
                Visible = true,
                Text = "Hardware Toggle"
            };

            var contextMenu = new ContextMenuStrip();
            contextMenu.Items.Add("Toggle Devices", null, ToggleDevices_Click);
            contextMenu.Items.Add("Refresh Status", null, RefreshStatus_Click);
            contextMenu.Items.Add("-");
            contextMenu.Items.Add("Preferences", null, Preferences_Click);
            contextMenu.Items.Add("-");
            contextMenu.Items.Add("Exit", null, Exit_Click);

            trayIcon.ContextMenuStrip = contextMenu;
            trayIcon.DoubleClick += ToggleDevices_Click;

            UpdateTrayIconAsync();
        }

        private void InitializeHotkey()
        {
            if (!useHotkey || selectedDevices.Count == 0) return;

            hotkeyWindow = new HotkeyMessageWindow();
            hotkeyManager = new HotkeyManager(hotkeyWindow.Handle);

            if (hotkeyManager.Register(hotkeyModifiers, hotkeyKey))
                hotkeyWindow.HotkeyPressed += (s, e) => ToggleDevices();
            else
                MessageBox.Show("Failed to register hotkey. It may be in use by another application.",
                    "Hotkey Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void InitializeStatusTimer()
        {
            statusTimer = new System.Windows.Forms.Timer { Interval = 10000 };
            statusTimer.Tick += (s, e) => UpdateTrayIconAsync();
            statusTimer.Start();
        }

        // Runs the WMI/SetupAPI status check on a background thread,
        // then marshals UI updates back to the main thread.
        private void UpdateTrayIconAsync()
        {
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                if (selectedDevices.Count == 0)
                {
                    SafeInvoke(() =>
                    {
                        trayIcon.Text = "Hardware Toggle\nNo devices selected";
                        trayIcon.Icon = SystemIcons.Application;
                    });
                    return;
                }

                int enabledCount = 0, disabledCount = 0;
                foreach (var device in selectedDevices)
                {
                    bool isEnabled = DeviceManager.GetDeviceStatus(device.DeviceId);
                    device.IsEnabled = isEnabled;
                    if (isEnabled) enabledCount++; else disabledCount++;
                }

                SafeInvoke(() =>
                {
                    string deviceInfo = selectedDevices.Count == 1
                        ? selectedDevices[0].Name
                        : $"{selectedDevices.Count} devices";

                    string hotkey = useHotkey
                        ? $"\nHotkey: {HotkeyManager.GetModifierString(hotkeyModifiers)}+{hotkeyKey}"
                        : "";

                    // NotifyIcon.Text has a 63-char limit
                    string text = $"{deviceInfo}\n{enabledCount} enabled, {disabledCount} disabled{hotkey}";
                    trayIcon.Text = text.Length > 63 ? text.Substring(0, 63) : text;

                    trayIcon.Icon = disabledCount == 0 ? SystemIcons.Information :
                                   enabledCount == 0 ? SystemIcons.Warning :
                                                        SystemIcons.Shield;
                });
            });
        }

        private void SafeInvoke(Action action)
        {
            if (_invokeForm.IsHandleCreated && !_invokeForm.IsDisposed)
            {
                try { _invokeForm.BeginInvoke(action); }
                catch { }
            }
        }

        private void ToggleDevices()
        {
            if (selectedDevices.Count == 0)
            {
                MessageBox.Show("Please select devices in Preferences first.",
                    "No Devices Selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Preferences_Click(null, null);
                return;
            }

            int successCount = 0, failCount = 0;
            var results = new List<string>();

            foreach (var device in selectedDevices)
            {
                bool currentStatus = DeviceManager.GetDeviceStatus(device.DeviceId);
                bool newStatus = !currentStatus;

                if (DeviceManager.ToggleDevice(device.DeviceId, newStatus))
                {
                    successCount++;
                    results.Add($"✓ {device.Name}: {(newStatus ? "Enabled" : "Disabled")}");
                }
                else
                {
                    failCount++;
                    results.Add($"✗ {device.Name}: Failed");
                }

                System.Threading.Thread.Sleep(300);
            }

            UpdateTrayIconAsync();

            string message = selectedDevices.Count == 1
                ? results[0]
                : $"Toggled {successCount} device(s) successfully" +
                  (failCount > 0 ? $", {failCount} failed" : "");

            trayIcon.ShowBalloonTip(3000, "Devices Toggled", message,
                failCount > 0 ? ToolTipIcon.Warning : ToolTipIcon.Info);
        }

        private void ToggleDevices_Click(object sender, EventArgs e) => ToggleDevices();

        private void RefreshStatus_Click(object sender, EventArgs e)
        {
            UpdateTrayIconAsync();
            trayIcon.ShowBalloonTip(1000, "Status Refreshed", "Device status updated", ToolTipIcon.Info);
        }

        private void Preferences_Click(object sender, EventArgs e)
        {
            hotkeyManager?.Unregister();

            var prefsForm = new PreferencesForm(selectedDevices, useHotkey, hotkeyModifiers, hotkeyKey);

            if (prefsForm.ShowDialog() == DialogResult.OK)
            {
                selectedDevices = prefsForm.SelectedDevices;
                useHotkey = prefsForm.UseHotkey;
                hotkeyModifiers = prefsForm.HotkeyModifiers;
                hotkeyKey = prefsForm.HotkeyKey;

                hotkeyWindow?.Dispose();
                hotkeyWindow = null;
                hotkeyManager = null;

                InitializeHotkey();
                UpdateTrayIconAsync();
            }
            else
            {
                // Re-register old hotkey if user cancelled
                if (useHotkey && selectedDevices.Count > 0)
                    InitializeHotkey();
            }
        }

        private void Exit_Click(object sender, EventArgs e)
        {
            hotkeyManager?.Unregister();
            hotkeyWindow?.Dispose();
            statusTimer?.Dispose();

            trayIcon.Visible = false;
            trayIcon.Dispose();

            _invokeForm?.Dispose();
            Application.Exit();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            if (!IsAdministrator())
            {
                var result = MessageBox.Show(
                    "This application requires administrator privileges to enable/disable hardware devices.\n\n" +
                    "Would you like to restart as administrator?",
                    "Administrator Required",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);

                if (result == DialogResult.Yes)
                    RestartAsAdministrator();

                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new HardwareToggleApp());
        }

        private static bool IsAdministrator()
        {
            var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var principal = new System.Security.Principal.WindowsPrincipal(identity);
            return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }

        private static void RestartAsAdministrator()
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    UseShellExecute = true,
                    WorkingDirectory = Environment.CurrentDirectory,
                    FileName = Application.ExecutablePath,
                    Verb = "runas"
                });
            }
            catch { /* User declined UAC */ }
        }
    }
}
