using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

static class EntryPoint
{
    public const string AppName = "KitajimaStudio";

    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool verify = args.Length == 2 && args[0] == "--verify";
        try
        {
            using (Icon appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            using (PianoWindow window = new PianoWindow(verify ? args[1] : null))
            {
                if (appIcon != null)
                    window.Icon = appIcon;
                Application.Run(window);
                return window.ExitCode;
            }
        }
        catch (Exception error)
        {
            if (verify)
                File.WriteAllText(args[1], error.ToString());
            else
                MessageBox.Show(error.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}

sealed class PianoWindow : Form
{
    static readonly Color Background = Color.FromArgb(20, 25, 34);
    static readonly Color Ink = Color.FromArgb(239, 242, 249);
    static readonly Color Muted = Color.FromArgb(166, 181, 202);
    static readonly Color Mint = Color.FromArgb(112, 231, 186);
    readonly Piano _piano;
    readonly PianoRecording _recording;
    readonly Keyboard _keys = new Keyboard();
    readonly FlkeyPanel _flkeyPanel;
    readonly FlkeyPads _daw = new FlkeyPads();
    bool _gameOpen;
    readonly Label _device = new Label();
    readonly Label _activity = new Label();
    readonly Label _range = new Label();
    readonly Button _syncButton;
    readonly CheckBox _loopMode;
    readonly Button _newTake, _openTake, _saveTake, _exportTake;
    bool _fileDialogOpen;
    bool _loopRunning;
    bool _waitingForLowestKey;
    bool _connected;
    readonly Timer _monitor = new Timer { Interval = 1500 };
    readonly bool[,] _held = new bool[16, 128];
    readonly bool[] _sustain = new bool[16];
    readonly int[] _pitchBend = new int[16];
    readonly int[] _reverb = new int[Piano.LiveChannelCount];
    int _instrument;
    EffectKind _effect;
    int _keyboardChannel;
    bool _metronome;
    readonly string _verifyPath;
    IntPtr _midi;
    string _port;
    int _mouseNote = -1;
    int _lastNote = -1;
    int _lastVelocity;
    int _verifyStep;
    bool _verificationPassed = true;
    public int ExitCode { get; private set; }

    public PianoWindow(string verifyPath)
    {
        _verifyPath = verifyPath;
        Text = EntryPoint.AppName;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1120, 565);
        MinimumSize = SizeFromClientSize(new Size(920, 490));
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Background;
        ForeColor = Ink;
        Font = new Font("Yu Gothic UI", 10);
        _piano = new Piano();
        _recording = new PianoRecording(_piano);

        Controls.Add(new Label
        {
            Text = EntryPoint.AppName, Location = new Point(23, 19), AutoSize = true,
            Font = new Font("Segoe UI", 22, FontStyle.Bold), ForeColor = Ink
        });
        _device.SetBounds(28, 82, 860, 29);
        _device.ForeColor = Muted;
        _device.AutoEllipsis = true;
        _device.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(_device);

        _range.SetBounds(891, 82, 201, 29);
        _range.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _range.TextAlign = ContentAlignment.TopRight;
        _range.ForeColor = Muted;
        Controls.Add(_range);

        Button game = MakeButton("ゲーム", 753, 24, 97);
        game.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        game.Click += (sender, args) => ShowGames();
        Controls.Add(game);

        _syncButton = MakeButton("音域を同期", 859, 24, 122);
        _syncButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _syncButton.Enabled = false;
        _syncButton.Click += (sender, args) => SetSyncWaiting(!_waitingForLowestKey);
        Controls.Add(_syncButton);

        Button reconnect = MakeButton("再接続", 990, 24, 102);
        reconnect.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        reconnect.Click += (sender, args) => Connect(true);
        Controls.Add(reconnect);

        _keys.Play = PlayOnScreen;
        _flkeyPanel = new FlkeyPanel(_keys) { BackColor = Background };
        _flkeyPanel.SetBounds(26, 116, 1068, 374);
        _flkeyPanel.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(_flkeyPanel);
        _flkeyPanel.TransportPressed += HandleTransport;
        _flkeyPanel.VolumeChanged += _piano.Volume;
        _flkeyPanel.TuningChanged += _piano.SetTuning;
        _flkeyPanel.ModulationChanged += value => ApplyModulation(_keyboardChannel, value);
        _flkeyPanel.TempoChanged += tempo =>
        {
            _recording.SetTempo(tempo);
            _piano.SetTempo(tempo);
        };
        _flkeyPanel.InstrumentSelected += instrument => _instrument = instrument;
        _flkeyPanel.EffectSelected += SelectEffect;
        _flkeyPanel.DrumPressed += PlayDrum;
        _recording.StateChanged += UpdateRecordingState;
        _recording.KeyChanged += (note, pressed) =>
        {
            if (pressed && !_waitingForLowestKey)
                _keys.ShowNote(note);
            UpdateKey(note);
            UpdateActivity();
        };

        _activity.SetBounds(28, 517, 502, 27);
        _activity.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _activity.ForeColor = Muted;
        _activity.AutoEllipsis = true;
        Controls.Add(_activity);

        _loopMode = new CheckBox
        {
            Text = "4小節ループ", Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat,
            TextAlign = ContentAlignment.MiddleCenter, BackColor = Color.FromArgb(36, 45, 59),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right
        };
        _loopMode.FlatAppearance.BorderColor = Color.FromArgb(66, 82, 105);
        _loopMode.FlatAppearance.CheckedBackColor = Color.FromArgb(34, 82, 72);
        _loopMode.SetBounds(543, 509, 125, 35);
        _loopMode.CheckedChanged += (sender, args) =>
        {
            if (_recording.LoopMode != _loopMode.Checked)
                _recording.SelectMode(_loopMode.Checked);
        };
        Controls.Add(_loopMode);
        _newTake = AddTakeButton("新規", 678, 86, () =>
        {
            if (ConfirmDiscard(_recording.Take))
                _recording.NewTake();
        });
        _openTake = AddTakeButton("開く", 774, 86, OpenTake);
        _saveTake = AddTakeButton("保存", 870, 86, () => SaveTake(false));
        _exportTake = AddTakeButton("MIDI書き出し", 966, 126, () => SaveTake(true));

        _monitor.Tick += (sender, args) =>
        {
            if (_piano.Error != null)
                ShowStatus(_piano.Error, false);
            else if (_midi == IntPtr.Zero || FindPort().Name != _port)
                Connect(false);
            else
                ConnectPanel();
        };
        Shown += (sender, args) =>
        {
            Connect(true);
            if (_verifyPath != null)
            {
                Timer test = new Timer { Interval = 220 };
                test.Tick += (source, tick) =>
                {
                    if (Verify())
                        return;
                    test.Dispose();
                    Close();
                };
                test.Start();
            }
            else
                _monitor.Start();
        };
        UpdateRecordingState();
    }

    Button AddTakeButton(string label, int x, int width, Action action)
    {
        Button button = MakeButton(label, x, 509, width);
        button.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        button.Click += (sender, args) => RunFileAction(action);
        Controls.Add(button);
        return button;
    }

    bool ConfirmDiscard(RecordingTake take)
    {
        return take == null || !take.Dirty ||
            MessageBox.Show(this, "保存していない録音があります。置き換えますか？", EntryPoint.AppName,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    void RunFileAction(Action action)
    {
        if (_fileDialogOpen || _recording.State != RecordingState.Idle)
            return;
        _fileDialogOpen = true;
        try
        {
            action();
        }
        catch (InvalidDataException error)
        {
            ShowFileError(error);
        }
        catch (IOException error)
        {
            ShowFileError(error);
        }
        catch (UnauthorizedAccessException error)
        {
            ShowFileError(error);
        }
        finally
        {
            _fileDialogOpen = false;
            UpdateRecordingState();
        }
    }

    void ShowFileError(Exception error)
    {
        MessageBox.Show(this, error.Message, EntryPoint.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    void OpenTake()
    {
        using (OpenFileDialog dialog = new OpenFileDialog { Filter = "KitajimaStudio録音 (*.kst)|*.kst" })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            RecordingTake take = RecordingTake.Load(dialog.FileName);
            if (!ConfirmDiscard(_recording.TakeForMode(take.Loop)))
                return;
            _flkeyPanel.ShowTempo(take.Tempo, false);
            _piano.SetTempo(take.Tempo);
            _recording.Load(take);
        }
    }

    void SaveTake(bool midi)
    {
        RecordingTake take = _recording.Take;
        if (take == null || !take.HasNotes)
            return;

        using (SaveFileDialog dialog = new SaveFileDialog
        {
            Filter = midi ? "標準MIDIファイル (*.mid)|*.mid" : "KitajimaStudio録音 (*.kst)|*.kst",
            DefaultExt = midi ? "mid" : "kst",
            FileName = "KitajimaStudio-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")
        })
        {
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                if (midi)
                    take.ExportMidi(dialog.FileName);
                else
                    take.Save(dialog.FileName);
            }
        }
    }

    void UpdateRecordingState()
    {
        bool idle = _recording.State == RecordingState.Idle;
        bool loop = _recording.LoopMode;
        _loopMode.Checked = loop;
        _loopMode.Enabled = idle;
        _openTake.Enabled = idle;
        _newTake.Enabled = _saveTake.Enabled = _exportTake.Enabled = idle && _recording.HasTake;
        bool loopRunning = loop && !idle;
        if (loop && _recording.Take != null)
        {
            int tempo = _recording.Take.Tempo;
            if (tempo != _flkeyPanel.Tempo)
                _piano.SetTempo(tempo);
            _flkeyPanel.ShowTempo(tempo, loopRunning);
        }
        else
            _flkeyPanel.ShowTempo(_flkeyPanel.Tempo, false);
        if (_metronome && loopRunning && !_loopRunning)
            _piano.SetMetronome(true);
        _loopRunning = loopRunning;
        UpdateActivity();
    }

    void HandleTransport(TransportButton button)
    {
        if (_gameOpen || _fileDialogOpen)
            return;

        switch (button)
        {
            case TransportButton.Record:
                _recording.Record(_flkeyPanel.Tempo, _sustain, _pitchBend, _reverb, _effect);
                break;
            case TransportButton.Play:
                _recording.Play();
                break;
            case TransportButton.Stop:
                _recording.Stop();
                break;
            case TransportButton.Metronome:
                SetMetronome(!_metronome);
                break;
        }
    }

    void SetMetronome(bool enabled)
    {
        _metronome = enabled;
        _piano.SetMetronome(enabled);
        _flkeyPanel.SetMetronome(enabled);
    }

    void ShowGames()
    {
        DialogResult choice;
        using (Form menu = new Form
        {
            Text = "ゲーム",
            AutoScaleMode = AutoScaleMode.Dpi,
            ClientSize = new Size(342, 84),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.CenterParent,
            BackColor = Background,
            ForeColor = Ink,
            Font = Font
        })
        {
            Button memory = MakeButton("記憶力テスト", 20, 22, 146);
            memory.DialogResult = DialogResult.OK;
            menu.Controls.Add(memory);
            menu.AcceptButton = memory;
            Button rhythm = MakeButton("リズムゲーム", 176, 22, 146);
            rhythm.DialogResult = DialogResult.Yes;
            menu.Controls.Add(rhythm);
            choice = menu.ShowDialog(this);
        }

        Func<string> findKeyboard = () => _port ?? FindPort().Name;
        if (choice != DialogResult.OK && choice != DialogResult.Yes)
            return;

        _gameOpen = true;
        _recording.Stop();
        SetMetronome(false);
        DisconnectPanel();
        try
        {
            if (choice == DialogResult.OK)
            {
                using (PadGame dialog = new PadGame(findKeyboard, _piano))
                    dialog.ShowDialog(this);
            }
            else
            {
                using (RhythmGame dialog = new RhythmGame(findKeyboard, _piano))
                    dialog.ShowDialog(this);
            }
        }
        finally
        {
            _gameOpen = false;
            ConnectPanel();
        }
    }

    Button MakeButton(string text, int x, int y, int width)
    {
        Button button = new Button
        {
            Text = text, FlatStyle = FlatStyle.Flat, ForeColor = Ink,
            BackColor = Color.FromArgb(36, 45, 59), Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderColor = Color.FromArgb(66, 82, 105);
        button.SetBounds(x, y, width, 35);
        return button;
    }

    void ShowStatus(string text, bool connected)
    {
        _device.Text = text;
        _device.ForeColor = connected ? Mint : Muted;
        _syncButton.Enabled = connected;
        _connected = connected;
        if (!connected && _waitingForLowestKey)
            SetSyncWaiting(false);
        else
            UpdateActivity();
    }

    void SetSyncWaiting(bool waiting)
    {
        _waitingForLowestKey = waiting;
        _syncButton.Text = waiting ? "同期を取消" : "音域を同期";
        UpdateActivity();
    }

    struct Port
    {
        public string Name;
        public uint Id;
    }

    static Port FindPort()
    {
        Port port = new Port();
        int best = 0;
        uint count = MidiInput.Count;
        for (uint i = 0; i < count; i++)
        {
            string name = MidiInput.GetName(i);
            if (name == null || name.IndexOf("FLkey", StringComparison.OrdinalIgnoreCase) < 0 ||
                name.IndexOf("DAW", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.StartsWith("MIDIIN2", StringComparison.OrdinalIgnoreCase))
                continue;
            int rank = name.Equals("FLkey MIDI", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
            if (rank > best)
            {
                port = new Port { Name = name, Id = i };
                best = rank;
            }
        }
        return port;
    }

    void Connect(bool force)
    {
        Port port = FindPort();
        if (!force && _midi != IntPtr.Zero && _port == port.Name)
            return;
        if (_midi != IntPtr.Zero)
        {
            Disconnect();
            Clear();
        }
        if (_piano.Error != null)
        {
            ShowStatus(_piano.Error, false);
            return;
        }
        if (port.Name == null)
        {
            ShowStatus("FLkeyをUSBで接続してください", false);
            return;
        }

        IntPtr handle;
        uint result = MidiInput.Open(port.Id, Handle, out handle);
        if (result != 0)
        {
            StringBuilder text = new StringBuilder(256);
            MidiInput.GetErrorText(result, text, (uint)text.Capacity);
            ShowStatus(result == 4 ? "MIDIポートを使用中です。他の音楽アプリを閉じて再接続してください。" :
                "MIDI接続エラー (" + result + ") " + text, false);
            return;
        }
        _midi = handle;
        _port = port.Name;
        ShowStatus("接続済み  ·  " + _port, true);
        ConnectPanel();
    }

    void ConnectPanel()
    {
        if (_gameOpen || _port == null || _daw.IsPresent())
            return;

        DisconnectPanel();
        try
        {
            _daw.Open(_port, Handle, true);
            _flkeyPanel.SetDawConnected(true);
        }
        catch (InvalidOperationException)
        {
            // The piano MIDI endpoint stays usable while the DAW endpoint is busy or missing.
        }
    }

    void DisconnectPanel()
    {
        _daw.Dispose();
        _flkeyPanel.SetDawConnected(false);
    }

    void Disconnect()
    {
        DisconnectPanel();
        _flkeyPanel.ResetWheels();
        IntPtr handle = _midi;
        _midi = IntPtr.Zero;
        _port = null;
        MidiInput.Close(handle);
    }

    protected override void WndProc(ref Message message)
    {
        if (_daw != null && _daw.OwnsInput(message.WParam))
        {
            if (message.Msg == MidiInput.Data || message.Msg == MidiInput.MoreData)
                _flkeyPanel.ReceiveDaw(unchecked((int)message.LParam.ToInt64()));
            else if (message.Msg == MidiInput.Closed)
                DisconnectPanel();
        }
        else if (_midi != IntPtr.Zero && message.WParam == _midi)
        {
            // MM_MIM_DATA and MM_MIM_MOREDATA both carry a packed MIDI message.
            if (message.Msg == MidiInput.Data || message.Msg == MidiInput.MoreData)
                Receive(unchecked((int)message.LParam.ToInt64()));
            else if (message.Msg == MidiInput.Closed)
            {
                _midi = IntPtr.Zero;
                _port = null;
                DisconnectPanel();
                _flkeyPanel.ResetWheels();
                Clear();
                ShowStatus("FLkeyを再接続しています…", false);
            }
        }
        base.WndProc(ref message);
    }

    void Receive(int packed)
    {
        _flkeyPanel.ReceiveMidi(packed);
        int kind = packed & 0xF0;
        int channel = packed & 0x0F;
        int key = (packed >> 8) & 0x7F;
        int value = (packed >> 16) & 0x7F;
        if (kind == 0x90 || kind == 0x80)
        {
            int velocity = kind == 0x90 ? value : 0;
            _held[channel, key] = velocity > 0;
            if (velocity > 0)
            {
                _keyboardChannel = channel;
                SetEffectAmount(channel, _reverb[Piano.ScreenChannel]);
            }
            _piano.Note(channel, key, velocity, instrument: _instrument);
            _recording.Capture(RecordedInput.Note, channel, key, velocity, _instrument);
            if (velocity > 0)
            {
                if (_waitingForLowestKey)
                {
                    _keys.SetLowestKey(key);
                    SetSyncWaiting(false);
                }
                else
                    _keys.ShowNote(key);
                _lastNote = key;
                _lastVelocity = velocity;
            }
            UpdateKey(key);
        }
        else if (kind == 0xE0)
        {
            SetPitchBend(channel, ((value << 7) | key) - Piano.PitchCenter);
            return;
        }
        else if (kind == 0xB0 && key == 1)
        {
            _keyboardChannel = channel;
            ApplyModulation(channel, value);
            return;
        }
        else if (kind == 0xB0 && (key == 64 || key == 121))
        {
            _sustain[channel] = key == 64 && value >= 64;
            _piano.Sustain(channel, _sustain[channel]);
            _recording.Capture(RecordedInput.Sustain, channel, value: _sustain[channel] ? 1 : 0);
            if (key == 121)
            {
                SetPitchBend(channel, 0);
                ApplyModulation(channel, 0);
            }
        }
        else if (kind == 0xB0 && (key == 120 || key == 123))
        {
            _piano.Clear(channel, key == 120);
            _recording.Capture(key == 120 ? RecordedInput.Silence : RecordedInput.ReleaseAll, channel);
            if (key == 120)
                _sustain[channel] = false;
            for (int note = 0; note < 128; note++)
            {
                _held[channel, note] = false;
                UpdateKey(note);
            }
        }
        else
            return;
        UpdateActivity();
    }

    void SetPitchBend(int channel, int offset)
    {
        if (_pitchBend[channel] == offset)
            return;
        _pitchBend[channel] = offset;
        _piano.PitchBend(channel, offset);
        _recording.Capture(RecordedInput.PitchBend, channel, value: offset);
    }

    void SelectEffect(EffectKind effect)
    {
        if (_effect == effect)
            return;
        _effect = effect;
        SetLiveEffect();
    }

    void SetLiveEffect()
    {
        for (int channel = 0; channel < Piano.LiveChannelCount; channel++)
        {
            _piano.SelectEffect(channel, _effect);
            _recording.Capture(RecordedInput.Effect, channel, value: (int)_effect);
        }
    }

    void PlayDrum(int note, int velocity)
    {
        _piano.Drum(Piano.ScreenChannel, note, velocity);
        _recording.Capture(RecordedInput.Drum, Piano.ScreenChannel, note, velocity);
    }

    void ApplyModulation(int channel, int value)
    {
        SetEffectAmount(channel, value);
        SetEffectAmount(Piano.ScreenChannel, value);
        _flkeyPanel.ShowModulation(value);
    }

    void SetEffectAmount(int channel, int value)
    {
        if (_reverb[channel] == value)
            return;
        _reverb[channel] = value;
        _piano.SetEffectAmount(channel, value);
        _recording.Capture(RecordedInput.Reverb, channel, value: value);
    }

    void PlayOnScreen(int note)
    {
        if (_mouseNote == note)
            return;
        int old = _mouseNote;
        _mouseNote = note;
        if (old >= 0)
        {
            _piano.Note(Piano.ScreenChannel, old, 0);
            _recording.Capture(RecordedInput.Note, Piano.ScreenChannel, old, 0);
            UpdateKey(old);
        }
        if (note >= 0)
        {
            _piano.Note(Piano.ScreenChannel, note, 92, instrument: _instrument);
            _recording.Capture(RecordedInput.Note, Piano.ScreenChannel, note, 92, _instrument);
            UpdateKey(note);
            _lastNote = note;
            _lastVelocity = 92;
        }
        UpdateActivity();
    }

    void UpdateKey(int note)
    {
        bool on = note == _mouseNote || _recording.IsKeyHeld(note);
        for (int channel = 0; channel < 16 && !on; channel++)
            on = _held[channel, note];
        _keys.SetKey(note, on);
    }

    void UpdateActivity()
    {
        string text = _lastNote < 0 ? "FLkeyを弾くか、画面の鍵盤をクリック" :
            Keyboard.NoteName(_lastNote) + "   ·   MIDI " + _lastNote + "   ·   強さ " + _lastVelocity;
        if (Array.Exists(_sustain, down => down))
            text += "   ·   サステイン";
        if (_waitingForLowestKey)
            text = "FLkeyの一番左の白鍵を押してください";
        string bar = _recording.LoopBar > 0 ? "   ·   " + _recording.LoopBar + "/4小節" : "";
        switch (_recording.State)
        {
            case RecordingState.Recording:
                text = "● 録音中" + bar + "   ·   " + text;
                break;
            case RecordingState.Playing:
                text = "▶ 再生中" + bar + "   ·   " + text;
                break;
            default:
                if (_recording.HasTake)
                    text = "録音済み   ·   " + text;
                break;
        }
        _activity.Text = text;
        _flkeyPanel.SetTransportState(_recording.State);
        string range = Keyboard.NoteName(_keys.Low) + " – " + Keyboard.NoteName(_keys.High);
        _range.Text = "表示音域  " + range;
        _flkeyPanel.ShowStatus(_connected, range);
    }

    void Clear()
    {
        _recording.Stop();
        _piano.Clear(-1, true);
        SetLiveEffect();
        Array.Clear(_held, 0, _held.Length);
        Array.Clear(_sustain, 0, _sustain.Length);
        Array.Clear(_pitchBend, 0, _pitchBend.Length);
        Array.Clear(_reverb, 0, _reverb.Length);
        _keyboardChannel = 0;
        _flkeyPanel.ShowModulation(0);
        _mouseNote = _lastNote = -1;
        _keys.Clear();
        UpdateActivity();
    }

    bool Verify()
    {
        switch (_verifyStep++)
        {
            case 0:
                if (_midi == IntPtr.Zero)
                    break;
                SendTestMidi(0x90, 60, 105);
                SendTestMidi(0x90, 64, 87);
                SendTestMidi(0xB0, 64, 127);
                _verificationPassed = _held[0, 60] && _held[0, 64] && _sustain[0];
                return true;
            case 1:
                SendTestMidi(0x80, 60, 0);
                SendTestMidi(0x90, 64, 0);
                _verificationPassed &= !_held[0, 60] && !_held[0, 64] && _sustain[0] && _piano.Peak > 100;
                return true;
            case 2:
                SendTestMidi(0xB0, 64, 0);
                _verificationPassed &= !_sustain[0];
                SendTestMidi(0x93, 85, 85);
                _verificationPassed &= _held[3, 85] && _lastNote == 85 &&
                    _keys.Low == 60 && _keys.High == 96 && _range.Text.Contains("C4");
                SendTestMidi(0x83, 85, 0);
                SendTestMidi(0x93, 36, 85);
                _verificationPassed &= !_held[3, 85] && _held[3, 36] && _lastNote == 36 &&
                    _keys.Low == 36 && _keys.High == 72;
                SendTestMidi(0x93, 36, 0);
                SetSyncWaiting(true);
                SendTestMidi(0x93, 60, 91);
                _verificationPassed &= !_waitingForLowestKey && _keys.Low == 60 && _keys.High == 96;
                SendTestMidi(0x93, 60, 0);
                SetSyncWaiting(true);
                SendTestMidi(0x93, 48, 77);
                _verificationPassed &= !_waitingForLowestKey && _keys.Low == 48 && _keys.High == 84;
                SendTestMidi(0x93, 48, 0);
                SendTestMidi(0x93, 127, 75);
                _verificationPassed &= _keys.High == 127 && _lastNote == 127;
                SendTestMidi(0x93, 127, 0);
                SendTestMidi(0x93, 0, 75);
                _verificationPassed &= _keys.Low == 0 && _lastNote == 0;
                SendTestMidi(0x93, 0, 0);
                return true;
            case 3:
                SetSyncWaiting(true);
                SendTestMidi(0x93, 49, 89);
                SendTestMidi(0x93, 49, 0);
                int screenNote = _keys.GetNoteAt(new Point(2, 2));
                _verificationPassed &= _keys.Low == 49 && screenNote == 49;
                PlayOnScreen(screenNote);
                _verificationPassed &= _lastNote == 49 && _mouseNote == 49;
                PlayOnScreen(-1);
                break;
        }
        bool passed = _midi != IntPtr.Zero && _verificationPassed && _piano.Error == null && _piano.Peak > 100;
        ExitCode = passed ? 0 : 2;
        File.WriteAllText(_verifyPath, _device.Text + Environment.NewLine +
            "Synthetic MIDI, octave following, exact sync, range edges, and mouse mapping: " + (_verificationPassed && _midi != IntPtr.Zero) +
            Environment.NewLine + "PCM peak: " + _piano.Peak + Environment.NewLine +
            "Audio error: " + (_piano.Error ?? "none") + Environment.NewLine + "Passed: " + passed);
        return false;
    }

    void SendTestMidi(int status, int data1, int data2)
    {
        SendMessage(Handle, MidiInput.Data, _midi, new IntPtr(status | (data1 << 8) | (data2 << 16)));
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _monitor.Dispose();
        Disconnect();
        _recording.Dispose();
        _piano.Dispose();
        base.OnFormClosed(e);
    }

    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
}

static class MidiInput
{
    public const int Closed = 0x3C2;
    public const int Data = 0x3C3;
    public const int MoreData = 0x3CC;

    public static uint Count { get { return midiInGetNumDevs(); } }

    public static string GetName(uint index)
    {
        MidiInCaps caps;
        return midiInGetDevCaps(new UIntPtr(index), out caps, (uint)Marshal.SizeOf(typeof(MidiInCaps))) == 0
            ? caps.Name.Trim()
            : null;
    }

    public static uint Open(uint device, IntPtr window, out IntPtr handle)
    {
        IntPtr opened;
        uint result = midiInOpen(out opened, device, window, IntPtr.Zero, 0x10000);
        if (result == 0)
        {
            result = midiInStart(opened);
            if (result != 0)
                midiInClose(opened);
        }
        handle = result == 0 ? opened : IntPtr.Zero;
        return result;
    }

    public static void Close(IntPtr handle)
    {
        if (handle == IntPtr.Zero)
            return;
        midiInStop(handle);
        midiInReset(handle);
        midiInClose(handle);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MidiInCaps
    {
        public ushort Manufacturer, Product;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Name;
        public uint Support;
    }

    [DllImport("winmm.dll")] static extern uint midiInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern uint midiInGetDevCaps(UIntPtr device, out MidiInCaps caps, uint size);
    [DllImport("winmm.dll")] static extern uint midiInOpen(out IntPtr handle, uint device, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] static extern uint midiInStart(IntPtr handle);
    [DllImport("winmm.dll")] static extern uint midiInStop(IntPtr handle);
    [DllImport("winmm.dll")] static extern uint midiInReset(IntPtr handle);
    [DllImport("winmm.dll")] static extern uint midiInClose(IntPtr handle);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "midiInGetErrorTextW", ExactSpelling = true)] public static extern uint GetErrorText(uint result, StringBuilder text, uint count);
}

sealed class Keyboard : Control
{
    const int NotesPerOctave = 12;
    const int KeySpan = 36;
    const int LastMidiNote = 127;
    public int Low { get; private set; }
    public int High { get { return Math.Min(LastMidiNote, Low + KeySpan); } }
    static readonly string[] Notes = { "C", "C♯", "D", "D♯", "E", "F", "F♯", "G", "G♯", "A", "A♯", "B" };
    readonly bool[] _on = new bool[128];
    readonly RectangleF[] _bounds = new RectangleF[128];
    public Action<int> Play;

    public Keyboard()
    {
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        Low = 48;
        UpdateAccessibleName();
        BackColor = Color.FromArgb(20, 25, 34);
        ResizeRedraw = true;
    }

    public static string NoteName(int note)
    {
        return Notes[note % 12] + (note / 12 - 1);
    }

    static bool Black(int note)
    {
        int pitch = note % 12;
        return pitch == 1 || pitch == 3 || pitch == 6 || pitch == 8 || pitch == 10;
    }

    public void SetLowestKey(int note)
    {
        int low = Math.Max(0, Math.Min(LastMidiNote, note));
        if (low == Low)
            return;
        Low = low;
        UpdateAccessibleName();
        Invalidate();
    }

    void UpdateAccessibleName()
    {
        AccessibleName = "ピアノ鍵盤 " + NoteName(Low) + "–" + NoteName(High);
    }

    public void ShowNote(int note)
    {
        if (note < Low)
        {
            int octaves = (Low - note + NotesPerOctave - 1) / NotesPerOctave;
            SetLowestKey(Low - octaves * NotesPerOctave);
        }
        else if (note > High)
        {
            int octaves = (note - High + NotesPerOctave - 1) / NotesPerOctave;
            SetLowestKey(Low + octaves * NotesPerOctave);
        }
    }

    public void SetKey(int note, bool on)
    {
        if (_on[note] == on)
            return;
        _on[note] = on;
        if (note >= Low && note <= High)
            Invalidate();
    }

    public void Clear()
    {
        Array.Clear(_on, 0, _on.Length);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        UpdateKeyBounds();
        for (int note = Low; note <= High; note++)
        {
            if (Black(note))
                continue;
            PaintKey(graphics, note, Color.FromArgb(233, 239, 247));
            RectangleF key = _bounds[note];
            if (note % NotesPerOctave == 0 || note == Low || note == High)
                TextRenderer.DrawText(graphics, NoteName(note), Font,
                    Rectangle.Round(new RectangleF(key.X, key.Bottom - 30, key.Width, 25)),
                    Color.FromArgb(38, 62, 79), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        for (int note = Low; note <= High; note++)
            if (Black(note))
                PaintKey(graphics, note, Color.FromArgb(38, 47, 63));
    }

    void UpdateKeyBounds()
    {
        const float BlackHalfWidth = .31f;
        int whites = 0;
        for (int note = Low; note <= High; note++)
            if (!Black(note))
                whites++;

        float left = Black(Low) ? BlackHalfWidth : 0;
        float right = Black(High) ? BlackHalfWidth : 0;
        float width = ClientSize.Width / (whites + left + right);
        float height = Math.Max(0, ClientSize.Height - 1);
        int whiteIndex = 0;
        for (int note = Low; note <= High; note++)
        {
            float x = (whiteIndex + left) * width;
            if (Black(note))
                _bounds[note] = new RectangleF(x - BlackHalfWidth * width, 0, 2 * BlackHalfWidth * width, height * .61f);
            else
            {
                _bounds[note] = new RectangleF(x, 0, Math.Max(0, width - 1), height);
                whiteIndex++;
            }
        }
    }

    void PaintKey(Graphics graphics, int note, Color normal)
    {
        RectangleF key = _bounds[note];
        using (SolidBrush brush = new SolidBrush(_on[note] ? Color.FromArgb(89, 211, 164) : normal))
            graphics.FillRectangle(brush, key);
        if (Black(note))
            using (Pen edge = new Pen(BackColor))
                graphics.DrawRectangle(edge, key.X, key.Y, key.Width, key.Height);
    }

    public int GetNoteAt(Point point)
    {
        UpdateKeyBounds();
        for (int note = Low; note <= High; note++)
            if (Black(note) && _bounds[note].Contains(point))
                return note;
        for (int note = Low; note <= High; note++)
            if (!Black(note) && _bounds[note].Contains(point))
                return note;
        return -1;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
            return;
        Capture = true;
        Play(GetNoteAt(e.Location));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Capture)
            Play(GetNoteAt(e.Location));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
            Capture = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture)
            Play(-1);
    }
}