using UnityEngine;
using TMPro; 
using UnityEngine.UI;
using System;
using System.Net;
using System.Net.Sockets;

public class AppManager : MonoBehaviour
{
    public static AppManager Instance { get; private set; } 

    [Header("UI References")]
    public TMP_Dropdown protocolDropdown; 
    public TMP_InputField ipInputField;
    public TMP_InputField portInputField;
    public TMP_Dropdown handDropdown;     
    public GameObject menuPanel;          
    
    [Header("Network Status References")]
    public TextMeshProUGUI networkStatusText; 
    public Button btnStart;                

    [Header("Build Info")]
    public TextMeshProUGUI versionText;   

    [Header("Visual Settings")]
    public Toggle visualizationToggle; 
    public bool ShowLandmarks => visualizationToggle != null && visualizationToggle.isOn;

    private enum WireFormat { Csv, CsvWithLoss, BinaryV2 }

    [Header("Debug and Experimental")]
    [Tooltip("Default wire format for a fresh install. HTSB v2 and CSV + loss require a compatible receiver.")]
    [SerializeField] private WireFormat defaultFormat;
    private TMP_Dropdown _formatDropdown;
    public bool UseCsvLoss { get; private set; }
    public bool UseBinaryTelemetry { get; private set; }

    public Toggle debugInfoToggle;
    public bool ShowDebugInfo => debugInfoToggle != null && debugInfoToggle.isOn;

    public Toggle videoStreamToggle;
    public bool ShowVideoStream => videoStreamToggle != null && videoStreamToggle.isOn;

    public Toggle headPoseToggle;
    public bool TrackHeadPose => headPoseToggle != null && headPoseToggle.isOn;

    [Header("Interaction Settings")]
    public GameObject[] rayInteractors;

    [Header("Hand Visuals")]
    public GameObject syntheticHandLeft;
    public GameObject syntheticHandRight;

    [Header("Logging Settings")]
    public string targetLogSource = "Left"; 

    [Header("Status")]
    public bool isStreaming = false;
    private string _connectionErrorMessage = ""; 
    private Color _statusColor = Color.green; // Persistent color cache

    public string ServerIP { get; private set; }
    public int ServerPort { get; private set; }
    public int SelectedProtocol { get; private set; } 
    public int SelectedHandMode { get; private set; } 

    private TelemetrySender _sender;
    private bool _starting;
    private bool _discoveryPending;
    private float _nextDiscovery;
    private string _lastNetworkError;
    private int _session;
    private string _lastDiscoveryHint;

    internal void SendTelemetry(TelemetrySender.Source source, byte[] bytes)
    {
        if (isStreaming) _sender?.Offer(source, bytes);
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) Destroy(this);
        else Instance = this;
    }

    private void Start()
    {
        // Automatically pulls from Project Settings > Player > Version
        string version = Application.version; 
        
        if (versionText != null) 
        {
            versionText.text = $"v{version}";
        }

        if (protocolDropdown != null)
        {
            protocolDropdown.onValueChanged.AddListener(OnProtocolChanged);
        }

        ipInputField.onValueChanged.AddListener(delegate { ClearError(); });
        portInputField.onValueChanged.AddListener(delegate { ClearError(); });
        // Use the scene's styled dropdown template in its existing horizontal layout.
        _formatDropdown = Instantiate(handDropdown, handDropdown.transform.parent);
        _formatDropdown.name = "Dropdown_TelemetryFormat";
        _formatDropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();
        _formatDropdown.ClearOptions();
        _formatDropdown.AddOptions(new System.Collections.Generic.List<string>
        {
            "CSV", "CSV + loss", "HTSB v2"
        });
        int format = PlayerPrefs.GetInt("TelemetryFormat", (int)defaultFormat);
        _formatDropdown.SetValueWithoutNotify(format >= 0 && format <= (int)WireFormat.BinaryV2 ? format : 0);
        _formatDropdown.onValueChanged.AddListener(_ => ClearError());

        // Load saved config (if any)
        LoadConfig();
        ApplyVideoCanvasVisibility();
    }

    private void SaveConfig()
    {
        // Save the current UI values to disk
        PlayerPrefs.SetInt("TelemetryFormat", _formatDropdown.value);
        PlayerPrefs.SetInt("SavedProtocol", protocolDropdown.value);
        PlayerPrefs.SetString("SavedIP", ipInputField.text);
        PlayerPrefs.SetString("SavedPort", portInputField.text);
        PlayerPrefs.SetInt("SavedHandMode", handDropdown.value);
        
        // Force write to disk immediately
        PlayerPrefs.Save(); 
        Debug.Log("[AppManager] Config Saved.");
    }

    private void LoadConfig()
    {
        // Restore protocol defaults before applying the saved address and port.
        if (PlayerPrefs.HasKey("SavedProtocol"))
        {
            int savedProto = PlayerPrefs.GetInt("SavedProtocol");
            // Restore all saved fields before discovery or network activity.
            protocolDropdown.SetValueWithoutNotify(savedProto);
        }

        if (protocolDropdown != null) OnProtocolChanged(protocolDropdown.value);
        // 2. Load IP (Overwrite the default set by the dropdown)
        if (protocolDropdown != null && protocolDropdown.value != 1 && PlayerPrefs.HasKey("SavedIP"))
        {
            ipInputField.text = PlayerPrefs.GetString("SavedIP");
        }

        // 3. Load Port
        if (PlayerPrefs.HasKey("SavedPort"))
        {
            portInputField.text = PlayerPrefs.GetString("SavedPort");
        }

        // 4. Load Hand Mode
        if (PlayerPrefs.HasKey("SavedHandMode"))
        {
            handDropdown.value = PlayerPrefs.GetInt("SavedHandMode");
        }
    }

    private void Update()
    {
        // If streaming, check if the user clicks the Left Menu Button
        // This is the flat button with three lines on the Left Quest Controller
        if (isStreaming && OVRInput.GetDown(OVRInput.Button.Start, OVRInput.Controller.LTouch))
        {
            StopStreaming(); 
        }

        if (_sender != null)
        {
            if (_sender.StartupFailed)
            {
                string error = _sender.Error;
                CloseSender();
                ShowError($"Cannot reach {ServerIP}:{ServerPort}. Check the receiver. {error}");
                return;
            }
            if (_sender.Connected)
            {
                if (_starting) BeginSession();
                else if (_lastNetworkError != null)
                {
                    _lastNetworkError = null;
                    SendLog("Telemetry reconnected");
                    UpdateStatusUI("Streaming Active", Color.green, true);
                }
            }
            else if (_sender.Error != null && _sender.Error != _lastNetworkError)
            {
                _lastNetworkError = _sender.Error;
                string message = $"Retrying {ServerIP}:{ServerPort} - {_lastNetworkError}";
                SendLog(message);
                UpdateStatusUI(_starting ? message + "\nPress Start to cancel" : message, Color.yellow, true);
            }
        }
        else if (!isStreaming)
        {
            ValidateNetwork();
            if (CanDiscover() && !_discoveryPending && Time.unscaledTime >= _nextDiscovery)
                DiscoverHost();
        }
    }
    
    private void OnDestroy()
    {
        _sender?.Dispose();
        _sender = null;
        if (protocolDropdown != null)
        {
            protocolDropdown.onValueChanged.RemoveListener(OnProtocolChanged);
        }
    }

    private void OnProtocolChanged(int index)
    {
        ClearError();
        if (index == 0) // UDP
        {
            if (ipInputField != null) ipInputField.text = "255.255.255.255";
            if (portInputField != null) portInputField.text = "9000";
            UpdateStatusUI("UDP Ready", Color.green, true);
        }
        else if (index == 1) // TCP (Wired / ADB)
        {
            if (ipInputField != null) ipInputField.text = "127.0.0.1";
            if (portInputField != null) portInputField.text = "8000"; 
        }
        else
        {
            ipInputField.text = "";
            portInputField.text = "8000";
        }
    }

    private bool CanDiscover()
    {
        return _sender == null && !isStreaming && protocolDropdown.value == 2 &&
            string.IsNullOrEmpty(_connectionErrorMessage) &&
            !ipInputField.isFocused && !portInputField.isFocused &&
            (string.IsNullOrWhiteSpace(ipInputField.text) || ipInputField.text == "192.168.1.1");
    }

    private async void DiscoverHost()
    {
        _discoveryPending = true;
        string previousPort = portInputField.text;
        IPEndPoint result = await HostDiscovery.FindAsync();
        if (!this) return;
        _discoveryPending = false;
        _nextDiscovery = Time.unscaledTime + 3f;
        if (result == null || !CanDiscover() || previousPort != portInputField.text) return;
        ipInputField.text = result.Address.ToString();
        portInputField.text = result.Port.ToString();
        _lastDiscoveryHint = $"Found {result}. Verify the address before starting.";
        SendLog(_lastDiscoveryHint);
    }

    private void CloseSender()
    {
        _sender?.Dispose();
        _sender = null;
        _starting = false;
        _lastNetworkError = null;
        _session++;
    }

    public void ClearError()
    {
        if (_starting) CloseSender();
        _connectionErrorMessage = "";
        _lastDiscoveryHint = null;
        _statusColor = Color.green;
    }

    private void ShowError(string message)
    {
        _connectionErrorMessage = message;
        UpdateStatusUI(message, Color.red, true);
    }

    private void ValidateNetwork()
    {
        if (!string.IsNullOrEmpty(_connectionErrorMessage))
        {
            UpdateStatusUI(_connectionErrorMessage, _statusColor, true);
            return;
        }
        if (protocolDropdown.value != 1 && Application.internetReachability == NetworkReachability.NotReachable)
        {
            UpdateStatusUI("No active network connection", Color.red, false);
            return;
        }
        if (CanDiscover())
        {
            UpdateStatusUI("Looking for a TCP host or enter PC IP", Color.yellow, true);
            return;
        }

        UpdateStatusUI(_lastDiscoveryHint ?? "System Ready", Color.green, true);
    }

    private void UpdateStatusUI(string message, Color color, bool canStart)
    {
        _statusColor = color; // Cache the color for the Update loop
        if (networkStatusText != null)
        {
            networkStatusText.text = message;
            networkStatusText.color = color;
        }

        if (btnStart != null)
        {
            btnStart.interactable = canStart;
            var breather = btnStart.GetComponent<UIButtonBreather>();
            if (breather != null) breather.enabled = canStart;
        }
    }

    public void OnStartStreaming()
    {
        if (isStreaming) return;
        if (_starting)
        {
            CloseSender();
            ShowError("Connection cancelled");
            return;
        }
        ClearError();
        SelectedProtocol = protocolDropdown.value;
        ServerIP = SelectedProtocol == 1 ? "127.0.0.1" : ipInputField.text.Trim();
        if (!IPAddress.TryParse(ServerIP, out IPAddress address) ||
            address.AddressFamily != AddressFamily.InterNetwork || address.Equals(IPAddress.Any) ||
            (SelectedProtocol != 0 && address.Equals(IPAddress.Broadcast)))
        {
            ShowError("Enter a valid IPv4 address");
            return;
        }
        if (!int.TryParse(portInputField.text, out int port) || port < 1 || port > 65535)
        {
            ShowError("Enter a port between 1 and 65535");
            return;
        }

        ServerPort = port;
        WireFormat format = (WireFormat)_formatDropdown.value;
        UseBinaryTelemetry = format == WireFormat.BinaryV2;
        UseCsvLoss = format == WireFormat.CsvWithLoss;
        SelectedHandMode = handDropdown.value;
        _sender = new TelemetrySender(address, port, SelectedProtocol != 0);
        _starting = true;
        UpdateStatusUI($"Connecting to {ServerIP}:{port}...\nPress Start to cancel", Color.yellow, true);
    }

    private async void BeginSession()
    {
        _starting = false;
        _lastNetworkError = null;
        SelectedHandMode = handDropdown.value;
        int session = ++_session;
        UpdateStatusUI("Streaming Active", Color.green, true);

        // Save the current config for next time
        SaveConfig();
        
        string protocolName = protocolDropdown.options[SelectedProtocol].text + " / " + _formatDropdown.captionText.text;
        string handName = handDropdown.options[SelectedHandMode].text;
        string statusMsg = $"Stream started! \nIP: {ServerIP} \nPort: {ServerPort} \nProtocol: {protocolName} \nHands: {handName}";
        SendLog(statusMsg);
        
        if(menuPanel != null) menuPanel.SetActive(false);

        ToggleRays(false);
        UpdateHandVisuals(SelectedHandMode);
        isStreaming = true;

        // Optional host->Quest video plane (separate from telemetry transport)
        if (ShowVideoStream)
        {
            if (string.Equals(ServerIP, "255.255.255.255", StringComparison.Ordinal))
            {
                ReportVideoError("Video requires a concrete host IP. Switch protocol to TCP/Wireless or enter host LAN IP.");
                return;
            }

            VideoStreamManager manager = FindFirstObjectByType<VideoStreamManager>();
            if (manager == null)
            {
                ReportVideoError("Video manager missing from scene.");
                return;
            }

            bool ok;
            try
            {
                ok = await manager.StartVideoSession(
                    ServerIP,
                    8765,
                    "720p30",
                    false
                );
            }
            catch (Exception ex)
            {
                ok = false;
                Debug.LogError($"[Video] Start failed: {ex.Message}");
            }

            if (!this || session != _session) return;
            if (!ok)
            {
                ReportVideoError("Video session failed to start.");
                return;
            }
        }
        else
        {
            ApplyVideoCanvasVisibility();
        }
    }

    private void ReportVideoError(string message)
    {
        SendLog(message);
        StopVideoSessionAsync("video_failure");
        FindFirstObjectByType<VideoStreamManager>()?.SetVideoUiVisible(false);
    }

    public void StopStreaming()
    {
        isStreaming = false;
        CloseSender();
        ClearError();
        StopVideoSessionAsync("user_stop");
        ApplyVideoCanvasVisibility();

        // Re-enable UI and Rays for interaction
        if (menuPanel != null) 
        {
            menuPanel.SetActive(true);
            MenuRecenter recenterScript = FindFirstObjectByType<MenuRecenter>();
            if (recenterScript != null) recenterScript.Recenter();
        }
        ToggleRays(true);

        SendLog("Streaming stopped by user.");
    }

    private async void StopVideoSessionAsync(string reason)
    {
        VideoStreamManager manager = FindFirstObjectByType<VideoStreamManager>();
        if (manager != null)
        {
            try
            {
                await manager.StopVideoSession(reason);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Video] Stop failed: {ex.Message}");
            }
        }
    }

    private void UpdateHandVisuals(int mode)
    {
        bool showLeft = (mode == 0 || mode == 1);
        bool showRight = (mode == 0 || mode == 2);

        if (syntheticHandLeft != null) syntheticHandLeft.SetActive(showLeft);
        if (syntheticHandRight != null) syntheticHandRight.SetActive(showRight);
    }

    private void ToggleRays(bool state)
    {
        if (rayInteractors == null) return;
        foreach (var ray in rayInteractors)
        {
            if (ray != null) ray.SetActive(state);
        }
    }

    private void SendLog(string message)
    {
        if (LogManager.Instance != null)
            LogManager.Instance.Log(targetLogSource, message);
        else
            Debug.Log($"[{targetLogSource}] {message}");
    }

    private void ApplyVideoCanvasVisibility()
    {
        VideoStreamManager manager = FindFirstObjectByType<VideoStreamManager>();
        if (manager == null)
        {
            return;
        }
        manager.SetVideoUiVisible(isStreaming && ShowVideoStream);
    }
}
