using System;
using System.Drawing;
using System.Windows.Forms;
using System.Management;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using System.Diagnostics;

namespace HardwareToggle
{
    public class HardwareDevice
    {
        public string Name { get; set; }
        public string DeviceId { get; set; }
        public string ClassGuid { get; set; }
        public bool IsEnabled { get; set; }
        public string Manufacturer { get; set; }
        public string DeviceClass { get; set; }
        public string LocationInfo { get; set; }
        public string HardwareIds { get; set; }

        public override string ToString()
        {
            var parts = new List<string> { Name };

            if (!string.IsNullOrEmpty(Manufacturer) && Manufacturer != "Unknown")
                parts.Add($"[{Manufacturer}]");

            if (!string.IsNullOrEmpty(LocationInfo))
                parts.Add($"({LocationInfo})");
            else if (!string.IsNullOrEmpty(DeviceClass))
                parts.Add($"({DeviceClass})");

            return string.Join(" ", parts);
        }

        public string GetDetailedInfo()
        {
            var info = new System.Text.StringBuilder();
            info.AppendLine($"Name: {Name}");
            if (!string.IsNullOrEmpty(Manufacturer))
                info.AppendLine($"Manufacturer: {Manufacturer}");
            if (!string.IsNullOrEmpty(DeviceClass))
                info.AppendLine($"Class: {DeviceClass}");
            if (!string.IsNullOrEmpty(LocationInfo))
                info.AppendLine($"Location: {LocationInfo}");
            info.AppendLine($"Device ID: {DeviceId}");
            if (!string.IsNullOrEmpty(HardwareIds))
                info.AppendLine($"Hardware ID: {HardwareIds}");
            return info.ToString();
        }
    }

    public class DeviceManager
    {
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern IntPtr SetupDiGetClassDevs(
            ref Guid ClassGuid,
            IntPtr Enumerator,
            IntPtr hwndParent,
            uint Flags);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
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

        private const uint DIGCF_PRESENT = 0x00000002;
        private const uint DIGCF_ALLCLASSES = 0x00000004;
        private const uint SPDRP_FRIENDLYNAME = 0x0000000C;
        private const uint SPDRP_DEVICEDESC = 0x00000000;
        private const uint DIF_PROPERTYCHANGE = 0x00000012;
        private const uint DICS_ENABLE = 0x00000001;
        private const uint DICS_DISABLE = 0x00000002;
        private const uint DICS_FLAG_GLOBAL = 0x00000001;
        private const uint DIF_REMOVE = 0x00000005;

        public static List<HardwareDevice> GetAllDevices()
        {
            var devices = new List<HardwareDevice>();

            try
            {
                // Test WMI connectivity first
                ManagementScope scope = new ManagementScope("\\\\.\\ROOT\\CIMV2");

                try
                {
                    scope.Connect();
                }
                catch (Exception ex)
                {
                    throw new Exception($"Cannot connect to WMI: {ex.Message}", ex);
                }

                var query = new ObjectQuery("SELECT * FROM Win32_PnPEntity");

                using (var searcher = new ManagementObjectSearcher(scope, query))
                {
                    // Set options for better reliability
                    searcher.Options.Timeout = TimeSpan.FromSeconds(10);

                    ManagementObjectCollection collection = null;

                    try
                    {
                        collection = searcher.Get();
                    }
                    catch (ManagementException ex)
                    {
                        throw new Exception($"WMI query failed: {ex.Message}\nError Code: {ex.ErrorCode}", ex);
                    }

                    if (collection == null || collection.Count == 0)
                    {
                        throw new Exception("WMI query returned no results. This might be a permissions issue.");
                    }

                    foreach (ManagementObject device in collection)
                    {
                        try
                        {
                            string name = device["Name"]?.ToString();
                            string deviceId = device["DeviceID"]?.ToString();

                            // Skip devices without proper identification
                            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(deviceId))
                                continue;

                            string classGuid = device["ClassGuid"]?.ToString();
                            string status = device["Status"]?.ToString();
                            string manufacturer = device["Manufacturer"]?.ToString();
                            string deviceClass = device["PNPClass"]?.ToString();
                            string locationInfo = device["LocationInformation"]?.ToString();

                            // Get hardware IDs
                            string hardwareId = "";
                            var hwIds = device["HardwareID"] as string[];
                            if (hwIds != null && hwIds.Length > 0)
                                hardwareId = hwIds[0];

                            devices.Add(new HardwareDevice
                            {
                                Name = name,
                                DeviceId = deviceId,
                                ClassGuid = classGuid ?? "",
                                IsEnabled = status == "OK",
                                Manufacturer = manufacturer ?? "Unknown",
                                DeviceClass = deviceClass ?? "",
                                LocationInfo = locationInfo ?? "",
                                HardwareIds = hardwareId
                            });
                        }
                        catch (Exception ex)
                        {
                            // Log individual device errors but continue
                            System.Diagnostics.Debug.WriteLine($"Error processing device: {ex.Message}");
                        }
                        finally
                        {
                            device?.Dispose();
                        }
                    }

                    collection?.Dispose();
                }
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new Exception("Access denied. Please ensure the application is running as Administrator.", ex);
            }
            catch (Exception ex)
            {
                throw new Exception($"Error retrieving devices: {ex.Message}", ex);
            }

            return devices.OrderBy(d => d.Name).ThenBy(d => d.Manufacturer).ToList();
        }

        public static bool ToggleDevice(string deviceId, bool enable)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "pnputil",
                    Arguments = enable ? $"/enable-device \"{deviceId}\"" : $"/disable-device \"{deviceId}\"",
                    Verb = "runas",
                    UseShellExecute = true,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                using (Process process = Process.Start(psi))
                {
                    process?.WaitForExit();
                    return process?.ExitCode == 0;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error toggling device: {ex.Message}\n\nMake sure you run this application as Administrator.",
                    "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        public static bool GetDeviceStatus(string deviceId)
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher(
                    $"SELECT * FROM Win32_PnPEntity WHERE DeviceID = '{deviceId.Replace("\\", "\\\\")}'"))
                {
                    foreach (ManagementObject device in searcher.Get())
                    {
                        string status = device["Status"]?.ToString();
                        return status == "OK";
                    }
                }
            }
            catch { }

            return false;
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

        private IntPtr _windowHandle;
        private int _currentId = 1;

        public HotkeyManager(IntPtr windowHandle)
        {
            _windowHandle = windowHandle;
        }

        public bool Register(uint modifiers, Keys key)
        {
            return RegisterHotKey(_windowHandle, _currentId, modifiers, (uint)key);
        }

        public void Unregister()
        {
            UnregisterHotKey(_windowHandle, _currentId);
        }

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
            {
                HotkeyPressed?.Invoke(this, EventArgs.Empty);
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            DestroyHandle();
        }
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
        private Button viewDetailsButton;
        private Label statusLabel;
        private TextBox searchBox;
        private List<HardwareDevice> allDevices;
        private List<HardwareDevice> pendingSelectedDevices;

        public List<HardwareDevice> SelectedDevices { get; private set; }
        public bool UseHotkey { get; private set; }
        public uint HotkeyModifiers { get; private set; }
        public Keys HotkeyKey { get; private set; }

        public PreferencesForm(List<HardwareDevice> currentDevices, bool useHotkey, uint modifiers, Keys key)
        {
            pendingSelectedDevices = currentDevices;
            InitializeComponents();
            LoadHotkeySettings(useHotkey, modifiers, key);
            this.Load += PreferencesForm_Load;
        }

        private void PreferencesForm_Load(object sender, EventArgs e)
        {
            LoadDevicesAsync();
        }

        private async void LoadDevicesAsync()
        {
            statusLabel.Text = "Loading devices...";
            statusLabel.ForeColor = Color.Blue;
            deviceListBox.Enabled = false;
            refreshButton.Enabled = false;
            saveButton.Enabled = false;
            searchBox.Enabled = false;
            selectAllButton.Enabled = false;
            selectNoneButton.Enabled = false;
            viewDetailsButton.Enabled = false;

            try
            {
                // Run the device enumeration on a background thread
                allDevices = await System.Threading.Tasks.Task.Run(() =>
                {
                    return DeviceManager.GetAllDevices();
                });

                if (allDevices == null || allDevices.Count == 0)
                {
                    statusLabel.Text = "No devices found - WMI may not be accessible";
                    statusLabel.ForeColor = Color.Orange;

                    MessageBox.Show(
                        "No devices were found. This can happen if:\n\n" +
                        "1. The application is not running as Administrator\n" +
                        "2. WMI service is not running\n" +
                        "3. Windows Management Instrumentation is disabled\n\n" +
                        "Please try:\n" +
                        "• Restarting the application as Administrator\n" +
                        "• Running 'services.msc' and ensuring 'Windows Management Instrumentation' is running\n" +
                        "• Checking Windows Event Viewer for WMI errors",
                        "No Devices Found",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }

                FilterDevices();

                // Check the previously selected devices
                if (pendingSelectedDevices != null && pendingSelectedDevices.Count > 0)
                {
                    for (int i = 0; i < deviceListBox.Items.Count; i++)
                    {
                        if (deviceListBox.Items[i] is HardwareDevice device)
                        {
                            if (pendingSelectedDevices.Any(d => d.DeviceId == device.DeviceId))
                            {
                                deviceListBox.SetItemChecked(i, true);
                            }
                        }
                    }
                }

                statusLabel.Text = $"Loaded {allDevices.Count} devices";
                statusLabel.ForeColor = Color.Green;
            }
            catch (Exception ex)
            {
                statusLabel.Text = "Error loading devices";
                statusLabel.ForeColor = Color.Red;

                string errorDetails = ex.InnerException != null
                    ? $"{ex.Message}\n\nDetails: {ex.InnerException.Message}"
                    : ex.Message;

                MessageBox.Show(
                    $"Error loading devices:\n\n{errorDetails}\n\n" +
                    "Troubleshooting steps:\n" +
                    "1. Ensure you're running as Administrator\n" +
                    "2. Check if WMI service is running (services.msc)\n" +
                    "3. Try running 'winmgmt /verifyrepository' in admin command prompt\n" +
                    "4. Check Windows Event Viewer for WMI errors",
                    "Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);

                allDevices = new List<HardwareDevice>();
            }
            finally
            {
                deviceListBox.Enabled = true;
                refreshButton.Enabled = true;
                saveButton.Enabled = true;
                searchBox.Enabled = true;
                selectAllButton.Enabled = true;
                selectNoneButton.Enabled = true;
                viewDetailsButton.Enabled = true;
            }
        }

        private void InitializeComponents()
        {
            this.Text = "Hardware Toggle - Preferences";
            this.Size = new Size(700, 550);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.FormBorderStyle = FormBorderStyle.Sizable;
            this.MinimumSize = new Size(700, 550);

            var deviceLabel = new Label
            {
                Text = "Select Hardware Device(s):",
                Location = new Point(20, 20),
                Size = new Size(660, 20)
            };

            searchBox = new TextBox
            {
                Location = new Point(20, 45),
                Size = new Size(560, 25),
                PlaceholderText = "Search devices..."
            };
            searchBox.TextChanged += SearchBox_TextChanged;

            refreshButton = new Button
            {
                Text = "Refresh",
                Location = new Point(590, 43),
                Size = new Size(80, 27)
            };
            refreshButton.Click += (s, e) => LoadDevicesAsync();

            deviceListBox = new CheckedListBox
            {
                Location = new Point(20, 75),
                Size = new Size(650, 200),
                CheckOnClick = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom
            };
            deviceListBox.SelectedIndexChanged += DeviceListBox_SelectedIndexChanged;

            var buttonPanel = new Panel
            {
                Location = new Point(20, 280),
                Size = new Size(650, 30),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };

            selectAllButton = new Button
            {
                Text = "Select All",
                Location = new Point(0, 0),
                Size = new Size(90, 27)
            };
            selectAllButton.Click += (s, e) => SetAllItems(true);

            selectNoneButton = new Button
            {
                Text = "Select None",
                Location = new Point(100, 0),
                Size = new Size(90, 27)
            };
            selectNoneButton.Click += (s, e) => SetAllItems(false);

            viewDetailsButton = new Button
            {
                Text = "View Details",
                Location = new Point(200, 0),
                Size = new Size(100, 27)
            };
            viewDetailsButton.Click += ViewDetailsButton_Click;

            buttonPanel.Controls.AddRange(new Control[] { selectAllButton, selectNoneButton, viewDetailsButton });

            statusLabel = new Label
            {
                Location = new Point(20, 315),
                Size = new Size(650, 20),
                ForeColor = Color.Gray,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };

            enableHotkeyCheckBox = new CheckBox
            {
                Text = "Enable Hotkey (toggles all selected devices)",
                Location = new Point(20, 345),
                Size = new Size(300, 20),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            enableHotkeyCheckBox.CheckedChanged += (s, e) => UpdateHotkeyControls();

            var modifierLabel = new Label
            {
                Text = "Modifier:",
                Location = new Point(40, 375),
                Size = new Size(80, 20),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };

            modifierComboBox = new ComboBox
            {
                Location = new Point(120, 372),
                Size = new Size(120, 25),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            modifierComboBox.Items.AddRange(new[] { "Ctrl", "Alt", "Shift", "Ctrl+Alt", "Ctrl+Shift", "Alt+Shift" });

            var keyLabel = new Label
            {
                Text = "Key:",
                Location = new Point(260, 375),
                Size = new Size(40, 20),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };

            keyComboBox = new ComboBox
            {
                Location = new Point(300, 372),
                Size = new Size(160, 25),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };

            for (int i = (int)Keys.F1; i <= (int)Keys.F12; i++)
                keyComboBox.Items.Add(((Keys)i).ToString());

            for (char c = 'A'; c <= 'Z'; c++)
                keyComboBox.Items.Add(c.ToString());

            saveButton = new Button
            {
                Text = "Save",
                Location = new Point(480, 420),
                Size = new Size(90, 30),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right
            };
            saveButton.Click += SaveButton_Click;

            cancelButton = new Button
            {
                Text = "Cancel",
                Location = new Point(580, 420),
                Size = new Size(90, 30),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right
            };
            cancelButton.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

            this.Controls.AddRange(new Control[] {
                deviceLabel, searchBox, refreshButton, deviceListBox, buttonPanel, statusLabel,
                enableHotkeyCheckBox, modifierLabel, modifierComboBox,
                keyLabel, keyComboBox, saveButton, cancelButton
            });
        }

        private void SearchBox_TextChanged(object sender, EventArgs e)
        {
            FilterDevices();
        }

        private void FilterDevices()
        {
            if (allDevices == null)
            {
                statusLabel.Text = "No devices loaded";
                return;
            }

            string searchText = searchBox.Text?.ToLower() ?? "";
            deviceListBox.Items.Clear();

            var filteredDevices = string.IsNullOrWhiteSpace(searchText)
                ? allDevices
                : allDevices.Where(d =>
                    (d.Name?.ToLower().Contains(searchText) ?? false) ||
                    (d.Manufacturer?.ToLower().Contains(searchText) ?? false) ||
                    (d.DeviceClass?.ToLower().Contains(searchText) ?? false) ||
                    (d.LocationInfo?.ToLower().Contains(searchText) ?? false) ||
                    (d.HardwareIds?.ToLower().Contains(searchText) ?? false)
                ).ToList();

            deviceListBox.Items.AddRange(filteredDevices.ToArray());
            statusLabel.Text = $"Showing {filteredDevices.Count} of {allDevices.Count} devices";
        }

        private void SetAllItems(bool check)
        {
            for (int i = 0; i < deviceListBox.Items.Count; i++)
            {
                deviceListBox.SetItemChecked(i, check);
            }
        }

        private void ViewDetailsButton_Click(object sender, EventArgs e)
        {
            if (deviceListBox.SelectedItem is HardwareDevice device)
            {
                MessageBox.Show(device.GetDetailedInfo(), "Device Details",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show("Please select a device to view details.", "No Selection",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void DeviceListBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (deviceListBox.SelectedItem is HardwareDevice device)
            {
                bool isEnabled = DeviceManager.GetDeviceStatus(device.DeviceId);
                statusLabel.Text = $"Selected: {device.Name} - Status: {(isEnabled ? "Enabled" : "Disabled")}";
                statusLabel.ForeColor = isEnabled ? Color.Green : Color.Red;
            }
        }

        private void LoadHotkeySettings(bool useHotkey, uint modifiers, Keys key)
        {
            enableHotkeyCheckBox.Checked = useHotkey;

            if ((modifiers & HotkeyManager.MOD_CONTROL) != 0 && (modifiers & HotkeyManager.MOD_ALT) != 0)
                modifierComboBox.SelectedIndex = 3;
            else if ((modifiers & HotkeyManager.MOD_CONTROL) != 0 && (modifiers & HotkeyManager.MOD_SHIFT) != 0)
                modifierComboBox.SelectedIndex = 4;
            else if ((modifiers & HotkeyManager.MOD_ALT) != 0 && (modifiers & HotkeyManager.MOD_SHIFT) != 0)
                modifierComboBox.SelectedIndex = 5;
            else if ((modifiers & HotkeyManager.MOD_CONTROL) != 0)
                modifierComboBox.SelectedIndex = 0;
            else if ((modifiers & HotkeyManager.MOD_ALT) != 0)
                modifierComboBox.SelectedIndex = 1;
            else if ((modifiers & HotkeyManager.MOD_SHIFT) != 0)
                modifierComboBox.SelectedIndex = 2;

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
            foreach (var item in deviceListBox.CheckedItems)
            {
                if (item is HardwareDevice device)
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

                string keyString = keyComboBox.SelectedItem.ToString();
                HotkeyKey = (Keys)Enum.Parse(typeof(Keys), keyString);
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
                    key.SetValue("DeviceCount", SelectedDevices.Count);

                    for (int i = 0; i < SelectedDevices.Count; i++)
                    {
                        key.SetValue($"DeviceId_{i}", SelectedDevices[i].DeviceId);
                        key.SetValue($"DeviceName_{i}", SelectedDevices[i].Name);
                    }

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
    }

    public class HardwareToggleApp : ApplicationContext
    {
        private NotifyIcon trayIcon;
        private List<HardwareDevice> selectedDevices;
        private bool useHotkey;
        private uint hotkeyModifiers;
        private Keys hotkeyKey;
        private HotkeyMessageWindow hotkeyWindow;
        private HotkeyManager hotkeyManager;
        private System.Windows.Forms.Timer statusTimer;

        public HardwareToggleApp()
        {
            selectedDevices = new List<HardwareDevice>();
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
                    if (key != null)
                    {
                        int deviceCount = (int)key.GetValue("DeviceCount", 0);

                        selectedDevices.Clear();
                        for (int i = 0; i < deviceCount; i++)
                        {
                            string deviceId = key.GetValue($"DeviceId_{i}") as string;
                            string deviceName = key.GetValue($"DeviceName_{i}") as string;

                            if (!string.IsNullOrEmpty(deviceId))
                            {
                                selectedDevices.Add(new HardwareDevice
                                {
                                    DeviceId = deviceId,
                                    Name = deviceName
                                });
                            }
                        }

                        useHotkey = (int)key.GetValue("UseHotkey", 0) == 1;
                        hotkeyModifiers = (uint)(int)key.GetValue("HotkeyModifiers", 0);
                        hotkeyKey = (Keys)(int)key.GetValue("HotkeyKey", 0);
                    }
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

            UpdateTrayIcon();

            var contextMenu = new ContextMenuStrip();
            contextMenu.Items.Add("Toggle Devices", null, ToggleDevices_Click);
            contextMenu.Items.Add("Refresh Status", null, RefreshStatus_Click);
            contextMenu.Items.Add("-");
            contextMenu.Items.Add("Preferences", null, Preferences_Click);
            contextMenu.Items.Add("-");
            contextMenu.Items.Add("Exit", null, Exit_Click);

            trayIcon.ContextMenuStrip = contextMenu;
            trayIcon.DoubleClick += ToggleDevices_Click;
        }

        private void InitializeHotkey()
        {
            if (useHotkey && selectedDevices.Count > 0)
            {
                hotkeyWindow = new HotkeyMessageWindow();
                hotkeyManager = new HotkeyManager(hotkeyWindow.Handle);

                if (hotkeyManager.Register(hotkeyModifiers, hotkeyKey))
                {
                    hotkeyWindow.HotkeyPressed += (s, e) => ToggleDevices();
                }
                else
                {
                    MessageBox.Show("Failed to register hotkey. It may be in use by another application.",
                        "Hotkey Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void InitializeStatusTimer()
        {
            statusTimer = new System.Windows.Forms.Timer
            {
                Interval = 5000
            };
            statusTimer.Tick += (s, e) => UpdateTrayIcon();
            statusTimer.Start();
        }

        private void UpdateTrayIcon()
        {
            if (selectedDevices.Count > 0)
            {
                int enabledCount = 0;
                foreach (var device in selectedDevices)
                {
                    bool isEnabled = DeviceManager.GetDeviceStatus(device.DeviceId);
                    device.IsEnabled = isEnabled;
                    if (isEnabled) enabledCount++;
                }

                string deviceInfo = selectedDevices.Count == 1
                    ? selectedDevices[0].Name
                    : $"{selectedDevices.Count} devices";

                string status = $"{enabledCount}/{selectedDevices.Count} enabled";
                string hotkey = useHotkey ? $"\nHotkey: {HotkeyManager.GetModifierString(hotkeyModifiers)}+{hotkeyKey}" : "";

                trayIcon.Text = $"{deviceInfo}\n{status}{hotkey}";

                trayIcon.Icon = enabledCount == selectedDevices.Count ? SystemIcons.Information :
                                enabledCount == 0 ? SystemIcons.Warning :
                                SystemIcons.Shield;
            }
            else
            {
                trayIcon.Text = "Hardware Toggle\nNo devices selected";
                trayIcon.Icon = SystemIcons.Application;
            }
        }

        private void ToggleDevices()
        {
            if (selectedDevices.Count == 0)
            {
                MessageBox.Show("Please select device(s) in Preferences first.",
                    "No Device Selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Preferences_Click(null, null);
                return;
            }

            int enabledCount = selectedDevices.Count(d => DeviceManager.GetDeviceStatus(d.DeviceId));
            bool shouldEnable = enabledCount < (selectedDevices.Count / 2.0);

            int successCount = 0;
            int failCount = 0;

            foreach (var device in selectedDevices)
            {
                if (DeviceManager.ToggleDevice(device.DeviceId, shouldEnable))
                    successCount++;
                else
                    failCount++;
            }

            System.Threading.Thread.Sleep(1000);
            UpdateTrayIcon();

            string message = $"{successCount} device(s) {(shouldEnable ? "enabled" : "disabled")}";
            if (failCount > 0)
                message += $"\n{failCount} device(s) failed";

            trayIcon.ShowBalloonTip(2000,
                "Devices Toggled",
                message,
                failCount > 0 ? ToolTipIcon.Warning : ToolTipIcon.Info);
        }

        private void ToggleDevices_Click(object sender, EventArgs e)
        {
            ToggleDevices();
        }

        private void RefreshStatus_Click(object sender, EventArgs e)
        {
            UpdateTrayIcon();
            trayIcon.ShowBalloonTip(1000, "Status Refreshed", "Device status updated", ToolTipIcon.Info);
        }

        private void Preferences_Click(object sender, EventArgs e)
        {
            if (hotkeyManager != null)
                hotkeyManager.Unregister();

            var prefsForm = new PreferencesForm(selectedDevices, useHotkey, hotkeyModifiers, hotkeyKey);

            if (prefsForm.ShowDialog() == DialogResult.OK)
            {
                selectedDevices = prefsForm.SelectedDevices;
                useHotkey = prefsForm.UseHotkey;
                hotkeyModifiers = prefsForm.HotkeyModifiers;
                hotkeyKey = prefsForm.HotkeyKey;

                if (hotkeyWindow != null)
                {
                    hotkeyWindow.Dispose();
                    hotkeyWindow = null;
                }

                InitializeHotkey();
                UpdateTrayIcon();
            }
            else
            {
                if (useHotkey && selectedDevices.Count > 0)
                    InitializeHotkey();
            }
        }

        private void Exit_Click(object sender, EventArgs e)
        {
            if (hotkeyManager != null)
                hotkeyManager.Unregister();

            if (hotkeyWindow != null)
                hotkeyWindow.Dispose();

            if (statusTimer != null)
                statusTimer.Dispose();

            trayIcon.Visible = false;
            trayIcon.Dispose();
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
                {
                    RestartAsAdministrator();
                }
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
            var startInfo = new ProcessStartInfo
            {
                UseShellExecute = true,
                WorkingDirectory = Environment.CurrentDirectory,
                FileName = Application.ExecutablePath,
                Verb = "runas"
            };

            try
            {
                Process.Start(startInfo);
            }
            catch
            {
            }
        }
    }
}