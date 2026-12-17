namespace Autopot
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Numerics;
    using System.Threading.Tasks;
    using ClickableTransparentOverlay.Win32;
    using GameHelper;
    using GameHelper.Plugin;
    using GameHelper.RemoteEnums;
    using GameHelper.RemoteObjects.Components;
    using GameHelper.Utils;
    using ImGuiNET;
    using Nefarius.ViGEm.Client;
    using Nefarius.ViGEm.Client.Targets;
    using Nefarius.ViGEm.Client.Targets.Xbox360;
    using Newtonsoft.Json;

    public sealed class AutopotCore : PCore<AutopotSettings>
    {
        private readonly Stopwatch key1Cooldown = Stopwatch.StartNew();
        private readonly Stopwatch key2Cooldown = Stopwatch.StartNew();

        private VitalsSnapshot lastVitals;
        private string serviceStatus = "Stopped";
        private string statusDetail = string.Empty;
        private bool safetyLogoutTriggered;
        private readonly Stopwatch safetyLogoutCooldown = new();
        private bool safetyLogoutWaitingRecovery;

        private ViGEmClient? _vigemClient;
        private IXbox360Controller? _vigemController;
        private bool _vigemReady;
        private bool _vigemInitAttempted;
        private string _vigemStatus = string.Empty;
        private readonly object _vigemLock = new();

        private string SettingPathname => get_plugin_config();

        private string L(string key, string fallback) => this.PluginText.T(key, fallback);

        private string F(string key, string fallback, params object[] args) => this.PluginText.F(key, fallback, args);

        public override void OnDisable()
        {
            DisposeViGEm();
        }

        public override void OnEnable(bool isGameOpened)
        {
            if (File.Exists(SettingPathname))
            {
                var content = File.ReadAllText(SettingPathname);
                Settings = JsonConvert.DeserializeObject<AutopotSettings>(content) ?? new AutopotSettings();
            }

            if (Settings.BypassControllerMode)
                InitializeViGEm();
        }

        public override void SaveSettings()
        {
            var dir = Path.GetDirectoryName(SettingPathname);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(SettingPathname, JsonConvert.SerializeObject(Settings, Formatting.Indented));
        }

        private void InitializeViGEm()
        {
            if (_vigemReady || _vigemInitAttempted) return;
            _vigemInitAttempted = true;
            try
            {
                _vigemClient = new ViGEmClient();
                _vigemController = _vigemClient.CreateXbox360Controller();
                _vigemController.Connect();
                _vigemReady = true;
                _vigemStatus = this.L("autopot.vigem.connected", "Virtual controller connected");
            }
            catch (Exception ex)
            {
                DisposeViGEm();
                _vigemStatus = this.F("autopot.vigem.failed", "Failed: {0}", ex.Message);
            }
        }

        private void DisposeViGEm()
        {
            try { _vigemController?.Disconnect(); } catch { }
            try { _vigemClient?.Dispose(); } catch { }
            _vigemController = null;
            _vigemClient = null;
            _vigemReady = false;
            _vigemInitAttempted = false;
        }

        private bool PressViGEmButton(Xbox360Button button)
        {
            if (!_vigemReady || _vigemController == null) return false;
            try
            {
                lock (_vigemLock)
                {
                    _vigemController.SetButtonState(button, true);
                    _vigemController.SubmitReport();
                }
                _ = Task.Run(async () =>
                {
                    await Task.Delay(100);
                    try
                    {
                        lock (_vigemLock)
                        {
                            _vigemController?.SetButtonState(button, false);
                            _vigemController?.SubmitReport();
                        }
                    }
                    catch { }
                });
                return true;
            }
            catch
            {
                return false;
            }
        }

        public override void DrawSettings()
        {
            RefreshVitals();
            ImGui.Columns(2, "autopot_settings", false);

            DrawVitalsColumn();
            ImGui.NextColumn();
            DrawConfigurationColumn();

            ImGui.Columns(1);
        }

        public override void DrawUI()
        {
            // Keep ViGEm in sync with the bypass checkbox without needing a restart.
            if (Settings.BypassControllerMode && !_vigemReady)
                InitializeViGEm();
            else if (!Settings.BypassControllerMode && _vigemReady)
                DisposeViGEm();

            RefreshVitals();
            UpdateServiceStatus();

            if (Settings.ShowVitalsOverlay && lastVitals.Valid)
                DrawVitalsOverlay();

            if (TrySafetyLogout())
                return;

            if (!Settings.EnableAutoPot)
                return;

            if (!CanExecute(out _))
                return;

            if (Core.GHSettings.EnableControllerMode && !Settings.BypassControllerMode)
                return;

            if (Core.States.InGameStateObject.GameUi.ChatParent.IsChatActive)
                return;

            if (!lastVitals.Valid)
                return;

            EvaluateTriggers();
        }

        private void DrawVitalsColumn()
        {
            ImGui.SeparatorText(this.L("autopot.current_vitals", "Current Vitals"));
            DrawVitalBar(this.L("autopot.life", "Life"), lastVitals.HpPercent, new Vector4(0.85f, 0.15f, 0.15f, 1f));
            DrawVitalBar(this.L("autopot.energy_shield", "Energy Shield"), lastVitals.EsPercent, new Vector4(0.92f, 0.92f, 0.92f, 1f));
            DrawVitalBar(this.L("autopot.mana", "Mana"), lastVitals.MpPercent, new Vector4(0.2f, 0.45f, 0.95f, 1f));

            ImGui.Spacing();
            ImGui.SeparatorText(this.L("autopot.vitals_overlay", "Vitals Overlay"));
            ImGui.Checkbox(this.L("autopot.show_in_game", "Show in game"), ref Settings.ShowVitalsOverlay);

            ImGui.Spacing();
            ImGui.SeparatorText(this.L("autopot.input_device", "Input Device"));
            DrawDeviceStatus();

            ImGui.Spacing();
            ImGui.SeparatorText(this.L("autopot.bound_keys", "Bound Keys"));
            ImGui.Text(this.F("autopot.key1_value", "Key 1: {0}", Settings.Key1));
            ImGui.Text(this.F("autopot.key2_value", "Key 2: {0}", Settings.Key2));
        }

        private void DrawConfigurationColumn()
        {
            ImGui.SeparatorText(this.L("autopot.configuration", "Configuration"));
            ImGui.Checkbox(this.L("autopot.enable", "Enable AutoPot"), ref Settings.EnableAutoPot);
            ImGui.SameLine();
            var statusColor = Settings.EnableAutoPot && serviceStatus == "Running"
                ? new Vector4(0.3f, 1f, 0.3f, 1f)
                : new Vector4(0.7f, 0.7f, 0.7f, 1f);
            ImGui.TextColored(statusColor,
                this.F("autopot.service_status", "Service Status: {0}", this.LocalizeServiceStatus(serviceStatus)));
            if (!string.IsNullOrEmpty(statusDetail))
                ImGuiHelper.ToolTip(LocalizeReason(statusDetail));

            ImGui.Spacing();
            DrawLogicModeCombo();

            ImGui.Spacing();
            DrawThresholdSliders();

            ImGui.Spacing();
            ImGui.SeparatorText(this.L("autopot.safety", "Safety (Auto-Logout)"));
            ImGui.TextDisabled(
                this.L("autopot.safety_hint", "Returns to character select via connection drop."));
            DrawSafetyLogoutRow(ref Settings.HpDisconnectEnabled, ref Settings.HpDisconnectPercent, "##hpdc", "HP");
            DrawSafetyLogoutRow(ref Settings.EsDisconnectEnabled, ref Settings.EsDisconnectPercent, "##esdc", "ES");
            DrawSafetyLogoutRow(ref Settings.MpDisconnectEnabled, ref Settings.MpDisconnectPercent, "##mpdc", "MP");
            ImGui.SetNextItemWidth(220);
            ImGui.SliderInt(
                this.L("autopot.logout_cooldown", "Cooldown after logout"),
                ref Settings.SafetyLogoutCooldownSeconds,
                0,
                600,
                Settings.SafetyLogoutCooldownSeconds <= 0
                    ? this.L("autopot.off", "Off")
                    : this.F("autopot.seconds", "{0} s", Settings.SafetyLogoutCooldownSeconds));
            ImGuiHelper.ToolTip(
                this.L("autopot.logout_cooldown_hint", "Prevents instant re-logout after reconnecting with low life/mana. 0 disables the timer."));
            ImGui.Checkbox(
                this.L("autopot.rearm_recovery", "Re-arm only after vitals recover"),
                ref Settings.SafetyLogoutRequireRecovery);
            ImGuiHelper.ToolTip(
                this.L("autopot.rearm_recovery_hint", "After a logout, auto-logout stays disabled until each enabled vital is above its threshold again."));

            ImGui.Spacing();
            ImGui.SeparatorText(this.L("autopot.hotkeys", "Hotkeys"));
            DrawHotkeyRow("key1", this.L("autopot.key1", "Key 1 (Life/Hybrid)"),
                ref Settings.Key1Enabled, ref Settings.Key1);
            DrawHotkeyRow("key2", this.L("autopot.key2", "Key 2 (Mana/Utility)"),
                ref Settings.Key2Enabled, ref Settings.Key2);

            ImGui.Spacing();
            ImGui.SeparatorText(this.L("autopot.input_delays", "Input Delays"));
            ImGui.SetNextItemWidth(220);
            ImGui.SliderInt(this.L("autopot.key1_delay", "Key1 Delay"), ref Settings.Key1DelayMs, 100, 10000,
                $"{Settings.Key1DelayMs} ms");
            ImGui.SetNextItemWidth(220);
            ImGui.SliderInt(this.L("autopot.key2_delay", "Key2 Delay"), ref Settings.Key2DelayMs, 100, 10000,
                $"{Settings.Key2DelayMs} ms");

            ImGui.Spacing();
            ImGui.Checkbox(this.L("autopot.run_hideout", "Run in hideout"), ref Settings.RunInHideout);
        }

        private void DrawLogicModeCombo()
        {
            if (ImGui.BeginCombo(this.L("autopot.logic_mode", "Logic Mode"), this.LogicModeLabel(Settings.LogicMode)))
            {
                foreach (var mode in LogicModeLabels.All)
                {
                    bool selected = Settings.LogicMode == mode;
                    if (ImGui.Selectable(this.LogicModeLabel(mode), selected))
                        Settings.LogicMode = mode;
                    if (selected)
                        ImGui.SetItemDefaultFocus();
                }
                ImGui.EndCombo();
            }
        }

        private void DrawThresholdSliders()
        {
            bool showHp = Settings.LogicMode is LogicMode.ManaAndLife or LogicMode.LifeOnly
                or LogicMode.EnergyShield or LogicMode.HybridLifeEs or LogicMode.ManaAndEs
                or LogicMode.LifeEsMana;
            bool showMp = Settings.LogicMode is LogicMode.ManaAndLife or LogicMode.ManaOnly
                or LogicMode.ManaAndEs or LogicMode.LifeEsMana;

            if (showHp)
            {
                string hpLabel = Settings.LogicMode switch
                {
                    LogicMode.EnergyShield => "ES",
                    LogicMode.ManaAndEs => "ES",
                    LogicMode.HybridLifeEs => "Life+ES",
                    _ => "HP",
                };
                ImGui.SetNextItemWidth(220);
                ImGui.SliderInt($"##hpthresh", ref Settings.HpThresholdPercent, 1, 99, $"{hpLabel} %d%%");
            }

            if (showMp)
            {
                ImGui.SetNextItemWidth(220);
                ImGui.SliderInt("##mpthresh", ref Settings.MpThresholdPercent, 1, 99, "MP %d%%");
            }
        }

        private void DrawSafetyLogoutRow(
            ref bool enabled,
            ref int thresholdPercent,
            string sliderId,
            string vitalLabel)
        {
            ImGui.Checkbox($"##en{sliderId}", ref enabled);
            ImGui.SameLine();
            ImGui.Text(this.L("autopot.logout_at", "Logout at"));
            ImGui.SameLine();
            ImGui.SetNextItemWidth(180);
            ImGui.SliderInt(sliderId, ref thresholdPercent, 1, 99, $"%d%% {vitalLabel}");
        }

        private void DrawHotkeyRow(string id, string label, ref bool enabled, ref VK key)
        {
            ImGui.Checkbox($"##en{id}", ref enabled);
            ImGui.SameLine();
            ImGui.Text(label);
            ImGui.SameLine();
            var tmp = key;
            if (ImGuiHelper.NonContinuousEnumComboBox($"##{id}", ref tmp))
                key = tmp;
        }

        private void DrawDeviceStatus()
        {
            bool vigem = InputDeviceStatus.IsViGEmBusInstalled();
            if (vigem)
                ImGui.TextColored(new Vector4(0.3f, 1f, 0.3f, 1f), this.L("autopot.vigem.installed", "ViGEmBus: Installed"));
            else
            {
                ImGui.TextColored(new Vector4(1f, 0.35f, 0.35f, 1f), this.L("autopot.vigem.not_installed", "ViGEmBus: Not installed"));
                ImGui.SameLine();
                if (ImGui.SmallButton(this.L("autopot.download", "[Download]")))
                    System.Diagnostics.Process.Start(new ProcessStartInfo(InputDeviceStatus.ViGEmDownloadLink) { UseShellExecute = true });
            }

            if (InputDeviceStatus.IsControllerConnected())
                ImGui.TextColored(new Vector4(0.3f, 1f, 0.3f, 1f), this.L("autopot.controller.detected", "Controller: Detected"));
            else
                ImGui.TextColored(new Vector4(0.6f, 0.6f, 0.6f, 1f), this.L("autopot.controller.not_detected", "Controller: Not detected"));

            ImGui.Spacing();
            if (Core.GHSettings.EnableControllerMode)
                ImGui.TextColored(new Vector4(1f, 0.75f, 0.2f, 1f), this.L("autopot.ui.controller", "PoE2 UI: Controller mode"));
            else
                ImGui.TextColored(new Vector4(0.6f, 0.6f, 0.6f, 1f), this.L("autopot.ui.keyboard", "PoE2 UI: Keyboard mode"));
            ImGuiHelper.ToolTip(this.L("autopot.ui.mode_hint", "In controller mode PoE2 ignores keyboard events — enable Controller bypass below."));

            ImGui.Spacing();
            ImGui.Checkbox(this.L("autopot.controller_bypass", "Controller bypass (ViGEmBus)"), ref Settings.BypassControllerMode);
            ImGuiHelper.ToolTip(
                this.L("autopot.controller_bypass_hint", "Creates a virtual Xbox 360 controller via ViGEmBus and injects button presses\ninstead of keyboard events. Required when PoE2 is in controller mode.\nViGEmBus driver must be installed."));

            if (Settings.BypassControllerMode)
            {
                ImGui.Spacing();
                if (_vigemReady)
                    ImGui.TextColored(new Vector4(0.3f, 1f, 0.3f, 1f), $"ViGEm: {_vigemStatus}");
                else
                    ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f),
                        $"ViGEm: {(_vigemStatus.Length > 0 ? _vigemStatus : this.L("autopot.initializing", "Initializing..."))}");

                ImGui.Spacing();
                ImGui.TextDisabled(this.L("autopot.hp_button", "HP flask / Key1 button:"));
                DrawXboxButtonCombo("##ctrlbtn1", ref Settings.ControllerKey1Button);
                ImGui.TextDisabled(this.L("autopot.mp_button", "MP flask / Key2 button:"));
                DrawXboxButtonCombo("##ctrlbtn2", ref Settings.ControllerKey2Button);
            }
        }

        private static void DrawXboxButtonCombo(string id, ref Xbox360Button current)
        {
            var allButtons = new[]
            {
                Xbox360Button.A, Xbox360Button.B, Xbox360Button.X, Xbox360Button.Y,
                Xbox360Button.LeftShoulder, Xbox360Button.RightShoulder,
                Xbox360Button.Up, Xbox360Button.Down, Xbox360Button.Left, Xbox360Button.Right,
                Xbox360Button.Start, Xbox360Button.Back,
                Xbox360Button.LeftThumb, Xbox360Button.RightThumb,
            };
            if (ImGui.BeginCombo(id, current.ToString()))
            {
                foreach (var btn in allButtons)
                {
                    bool sel = current == btn;
                    if (ImGui.Selectable(btn.ToString(), sel))
                        current = btn;
                    if (sel) ImGui.SetItemDefaultFocus();
                }
                ImGui.EndCombo();
            }
        }

        private static void DrawVitalBar(string label, int percent, Vector4 fillColor)
        {
            ImGui.Text($"{label}");
            var avail = ImGui.GetContentRegionAvail().X;
            var barHeight = 18f;
            var pos = ImGui.GetCursorScreenPos();
            var drawList = ImGui.GetWindowDrawList();
            var bgMin = pos;
            var bgMax = new Vector2(pos.X + avail, pos.Y + barHeight);
            drawList.AddRectFilled(bgMin, bgMax, ImGuiHelper.Color(new Vector4(0.15f, 0.15f, 0.15f, 1f)), 3f);
            float fillW = avail * Math.Clamp(percent, 0, 100) / 100f;
            if (fillW > 0)
                drawList.AddRectFilled(bgMin, new Vector2(pos.X + fillW, pos.Y + barHeight), ImGuiHelper.Color(fillColor), 3f);
            var text = $"{percent}%";
            var textSize = ImGui.CalcTextSize(text);
            drawList.AddText(new Vector2(pos.X + (avail - textSize.X) * 0.5f, pos.Y + (barHeight - textSize.Y) * 0.5f),
                ImGuiHelper.Color(new Vector4(1f, 1f, 1f, 1f)), text);
            ImGui.Dummy(new Vector2(avail, barHeight + 4f));
        }

        private void DrawVitalsOverlay()
        {
            ImGui.SetNextWindowBgAlpha(0.55f);
            ImGui.SetNextWindowSize(new Vector2(220, 0), ImGuiCond.FirstUseEver);
            if (!ImGui.Begin(this.PluginText.Title("autopot.overlay_title", "AutoPot Vitals", "AutopotVitals"),
                    ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.End();
                return;
            }

            DrawVitalBar(this.L("autopot.life", "Life"), lastVitals.HpPercent, new Vector4(0.85f, 0.15f, 0.15f, 1f));
            DrawVitalBar("ES", lastVitals.EsPercent, new Vector4(0.92f, 0.92f, 0.92f, 1f));
            DrawVitalBar(this.L("autopot.mana", "Mana"), lastVitals.MpPercent, new Vector4(0.2f, 0.45f, 0.95f, 1f));
            ImGui.End();
        }

        private void EvaluateTriggers()
        {
            bool key1Trigger = Settings.Key1Enabled && ShouldTriggerKey1(lastVitals);
            bool key2Trigger = Settings.Key2Enabled && ShouldTriggerKey2(lastVitals);

            if (key1Trigger && key1Cooldown.ElapsedMilliseconds >= Settings.Key1DelayMs)
            {
                bool sent = _vigemReady
                    ? PressViGEmButton(Settings.ControllerKey1Button)
                    : MiscHelper.KeyUp(Settings.Key1);
                if (sent) key1Cooldown.Restart();
            }

            if (key2Trigger && key2Cooldown.ElapsedMilliseconds >= Settings.Key2DelayMs)
            {
                bool sent = _vigemReady
                    ? PressViGEmButton(Settings.ControllerKey2Button)
                    : MiscHelper.KeyUp(Settings.Key2);
                if (sent) key2Cooldown.Restart();
            }
        }

        private bool ShouldTriggerKey1(VitalsSnapshot v) => Settings.LogicMode switch
        {
            LogicMode.ManaAndLife => v.HpPercent <= Settings.HpThresholdPercent,
            LogicMode.LifeOnly => v.HpPercent <= Settings.HpThresholdPercent,
            LogicMode.EnergyShield => v.EsPercent <= Settings.HpThresholdPercent,
            LogicMode.HybridLifeEs => v.HybridPercent <= Settings.HpThresholdPercent,
            LogicMode.ManaOnly => false,
            LogicMode.ManaAndEs => v.EsPercent <= Settings.HpThresholdPercent,
            LogicMode.LifeEsMana => v.HpPercent <= Settings.HpThresholdPercent || v.EsPercent <= Settings.HpThresholdPercent,
            _ => false,
        };

        private bool ShouldTriggerKey2(VitalsSnapshot v) => Settings.LogicMode switch
        {
            LogicMode.ManaAndLife => v.MpPercent <= Settings.MpThresholdPercent,
            LogicMode.LifeOnly => false,
            LogicMode.EnergyShield => false,
            LogicMode.HybridLifeEs => false,
            LogicMode.ManaOnly => v.MpPercent <= Settings.MpThresholdPercent,
            LogicMode.ManaAndEs => v.MpPercent <= Settings.MpThresholdPercent,
            LogicMode.LifeEsMana => v.MpPercent <= Settings.MpThresholdPercent,
            _ => false,
        };

        private bool TrySafetyLogout()
        {
            if (safetyLogoutTriggered)
                return true;

            if (!Settings.HpDisconnectEnabled && !Settings.EsDisconnectEnabled && !Settings.MpDisconnectEnabled)
                return false;

            if (!IsSafetyLogoutRearmed())
                return false;

            if (!CanSafetyLogout(out _))
                return false;

            if (!lastVitals.Valid)
                return false;

            if (Settings.HpDisconnectEnabled && lastVitals.HpPercent <= Settings.HpDisconnectPercent)
            {
                TriggerSafetyLogout("HP");
                return true;
            }

            if (Settings.EsDisconnectEnabled && lastVitals.HasEnergyShield
                && lastVitals.EsPercent <= Settings.EsDisconnectPercent)
            {
                TriggerSafetyLogout("ES");
                return true;
            }

            if (Settings.MpDisconnectEnabled && lastVitals.MpPercent <= Settings.MpDisconnectPercent)
            {
                TriggerSafetyLogout("MP");
                return true;
            }

            return false;
        }

        private void TriggerSafetyLogout(string vital)
        {
            safetyLogoutTriggered = true;
            safetyLogoutCooldown.Restart();
            safetyLogoutWaitingRecovery = Settings.SafetyLogoutRequireRecovery;
            MiscHelper.KillTCPConnectionForProcess(Core.Process.Pid);
            statusDetail = $"Auto-logout triggered ({vital}).";
        }

        private bool IsSafetyLogoutRearmed()
        {
            if (Settings.SafetyLogoutCooldownSeconds > 0 &&
                safetyLogoutCooldown.IsRunning &&
                safetyLogoutCooldown.Elapsed.TotalSeconds < Settings.SafetyLogoutCooldownSeconds)
            {
                return false;
            }

            if (safetyLogoutWaitingRecovery && !AreSafetyLogoutVitalsRecovered())
            {
                return false;
            }

            safetyLogoutWaitingRecovery = false;
            return true;
        }

        private bool AreSafetyLogoutVitalsRecovered()
        {
            if (!lastVitals.Valid)
            {
                return false;
            }

            if (Settings.HpDisconnectEnabled && lastVitals.HpPercent <= Settings.HpDisconnectPercent)
            {
                return false;
            }

            if (Settings.EsDisconnectEnabled && lastVitals.HasEnergyShield
                && lastVitals.EsPercent <= Settings.EsDisconnectPercent)
            {
                return false;
            }

            if (Settings.MpDisconnectEnabled && lastVitals.MpPercent <= Settings.MpDisconnectPercent)
            {
                return false;
            }

            return true;
        }

        private bool CanSafetyLogout(out string reason)
        {
            if (Core.States.GameCurrentState != GameStateTypes.InGameState)
            {
                reason = $"Game state is {Core.States.GameCurrentState}, not InGameState.";
                safetyLogoutTriggered = false;
                return false;
            }

            var area = Core.States.InGameStateObject.CurrentWorldInstance.AreaDetails;
            if (area.IsTown)
            {
                reason = "Player is in town.";
                return false;
            }

            if (!Core.States.InGameStateObject.CurrentAreaInstance.Player.TryGetComponent<Life>(out var life))
            {
                reason = "Cannot read player Life component.";
                return false;
            }

            if (life.Health.Current <= 0)
            {
                reason = "Player is dead.";
                safetyLogoutTriggered = false;
                return false;
            }

            if (Core.States.InGameStateObject.CurrentAreaInstance.Player.TryGetComponent<Buffs>(out var buffs)
                && buffs.StatusEffects.ContainsKey("grace_period"))
            {
                reason = "Player has grace period.";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        private void RefreshVitals()
        {
            if (Core.States.GameCurrentState != GameStateTypes.InGameState)
            {
                lastVitals = default;
                safetyLogoutTriggered = false;
                return;
            }

            if (Core.States.InGameStateObject.CurrentAreaInstance.Player.TryGetComponent<Life>(out var life))
                lastVitals = VitalsSnapshot.FromLife(life);
            else
                lastVitals = default;
        }

        private void UpdateServiceStatus()
        {
            if (!Settings.EnableAutoPot)
            {
                serviceStatus = "Stopped";
                statusDetail = "Enable AutoPot to start monitoring.";
                return;
            }

            if (CanExecute(out var reason))
            {
                serviceStatus = "Running";
                statusDetail = "Monitoring vitals and pressing configured keys.";
            }
            else
            {
                serviceStatus = "Stopped";
                statusDetail = reason;
            }
        }

        private bool CanExecute(out string reason)
        {
            if (Core.States.GameCurrentState != GameStateTypes.InGameState)
            {
                reason = $"Game state is {Core.States.GameCurrentState}, not InGameState.";
                return false;
            }

            if (!Core.Process.Foreground)
            {
                reason = "Game window is not in the foreground.";
                return false;
            }

            var area = Core.States.InGameStateObject.CurrentWorldInstance.AreaDetails;
            if (area.IsTown)
            {
                reason = "Player is in town.";
                return false;
            }

            if (!Settings.RunInHideout && area.IsHideout)
            {
                reason = "Player is in hideout (enable 'Run in hideout' to allow).";
                return false;
            }

            if (!Core.States.InGameStateObject.CurrentAreaInstance.Player.TryGetComponent<Life>(out var life))
            {
                reason = "Cannot read player Life component.";
                return false;
            }

            if (life.Health.Current <= 0)
            {
                reason = "Player is dead.";
                return false;
            }

            if (Core.States.InGameStateObject.CurrentAreaInstance.Player.TryGetComponent<Buffs>(out var buffs)
                && buffs.StatusEffects.ContainsKey("grace_period"))
            {
                reason = "Player has grace period.";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        private string LogicModeLabel(LogicMode mode) => mode switch
        {
            LogicMode.ManaAndLife => this.L("autopot.logic.mana_life", "Mana + Life"),
            LogicMode.LifeOnly => this.L("autopot.logic.life", "Life Only"),
            LogicMode.EnergyShield => this.L("autopot.logic.es", "Energy Shield (CI/LL)"),
            LogicMode.HybridLifeEs => this.L("autopot.logic.hybrid", "Hybrid (Life & ES)"),
            LogicMode.ManaOnly => this.L("autopot.logic.mana", "Mana"),
            LogicMode.ManaAndEs => this.L("autopot.logic.mana_es", "Mana + ES"),
            LogicMode.LifeEsMana => this.L("autopot.logic.all", "Life + ES + Mana"),
            _ => mode.ToString(),
        };

        private string LocalizeServiceStatus(string status) => status switch
        {
            "Running" => this.L("autopot.status.running", "Running"),
            "Stopped" => this.L("autopot.status.stopped", "Stopped"),
            _ => status,
        };

        private string LocalizeReason(string reason)
        {
            if (string.IsNullOrEmpty(reason))
                return reason;

            return reason switch
            {
                "Enable AutoPot to start monitoring." => this.L("autopot.reason.enable", "Enable AutoPot to start monitoring."),
                "Monitoring vitals and pressing configured keys." => this.L("autopot.reason.monitoring", "Monitoring vitals and pressing configured keys."),
                "Game window is not in the foreground." => this.L("autopot.reason.background", "Game window is not in the foreground."),
                "Player is in town." => this.L("autopot.reason.town", "Player is in town."),
                "Cannot read player Life component." => this.L("autopot.reason.life", "Cannot read player Life component."),
                "Player is dead." => this.L("autopot.reason.dead", "Player is dead."),
                "Player has grace period." => this.L("autopot.reason.grace", "Player has grace period."),
                "Player is in hideout (enable 'Run in hideout' to allow)." =>
                    this.L("autopot.reason.hideout", "Player is in hideout (enable 'Run in hideout' to allow)."),
                _ => reason,
            };
        }
    }
}
