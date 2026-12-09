using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

sealed class RhythmGame : PadGameWindow
{
    enum Judgment { Pending, Hit, Miss }

    const int Columns = FlkeyPads.Count / 2;
    const int CountInSteps = 8;
    const int HitToleranceMs = 100;
    const int CalibrationSamples = 7;
    const int CalibrationIntervalMs = 500;
    const int CalibrationFlashMs = 125;
    const int CalibrationColumnMs = 50;
    const int CalibrationTravelMs = (Columns - 1) * CalibrationColumnMs;
    const int CalibrationLimitMs = 45000;
    const int MaxDelayMs = RhythmSong.ShortestStepMs * 2 - HitToleranceMs;
    const int AudioLeadMs = 60; // The piano mixer queues seven 10 ms buffers.
    static readonly Color Guide = Color.FromArgb(52, 52, 52);
    static readonly Color Traveling = Color.FromArgb(0, 105, 255);
    static readonly Color Target = Color.FromArgb(255, 180, 0);
    static readonly Color Hit = Color.FromArgb(0, 210, 40);
    static readonly Color Miss = Color.FromArgb(255, 0, 0);

    readonly Stopwatch _clock = new Stopwatch();
    readonly ComboBox _songPicker = new ComboBox();
    RhythmSong _song = RhythmSong.Library[0];
    Judgment[] _judgments;
    readonly Color[] _lights = new Color[FlkeyPads.Count];
    readonly int[] _samples = new int[CalibrationSamples];
    readonly string _calibrationPath;
    int? _delayMs;
    bool _calibrating;
    int _sampleCount;
    long _nextCue;
    long _cueShownAt;
    bool _cueAudioQueued;
    bool _cueLit;
    bool _cueAccepted;
    int _musicStep;
    int _nextJudgment;
    int _hits;
    int _misses;
    int _strays;

    public RhythmGame(Func<string> findKeyboard, Piano piano)
        : base("リズムゲーム", "右端の白いパッドが黄色に変わったら、その段の右端を押してください。", findKeyboard, piano, 42)
    {
        GameTimer.Interval = 10;
        Label songLabel = new Label { Text = "曲", AutoSize = true, Location = new Point(22, 178) };
        Controls.Add(songLabel);
        _songPicker.AccessibleName = "曲";
        _songPicker.DropDownStyle = ComboBoxStyle.DropDownList;
        _songPicker.SetBounds(56, 173, 362, 25);
        _songPicker.Items.AddRange(RhythmSong.Library);
        _songPicker.SelectedIndex = 0;
        _songPicker.SelectedIndexChanged += (sender, args) =>
        {
            _song = (RhythmSong)_songPicker.SelectedItem;
            ResetScore();
            Status.Text = "選んだ曲で遊ぶには「開始」または「再挑戦」を押してください。";
        };
        Controls.Add(_songPicker);
        _calibrationPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KitajimaStudio", "rhythm-delay.txt");
        _delayMs = LoadDelay(_calibrationPath);
        if (_delayMs.HasValue)
            Status.Text = "校正済み　反応の遅延 " + _delayMs.Value + " ms";
        AddActivityButton("校正", BeginCalibration);
        Shown += (sender, args) => PreviewPads(() => DrawGuides(Guide));
        UpdateScore();
    }

    int StepMs { get { return _song.StepMs; } }
    int BeatMs { get { return StepMs * 2; } }
    int IntroMs { get { return CountInSteps * StepMs; } }
    int TravelMs { get { return (Columns - 1) * StepMs; } }

    protected override void SetPlaying(bool playing)
    {
        base.SetPlaying(playing);
        _songPicker.Enabled = !playing;
    }

    int HitStartMs { get { return Math.Max(0, _delayMs.GetValueOrDefault(HitToleranceMs) - HitToleranceMs); } }
    int HitEndMs { get { return _delayMs.GetValueOrDefault(HitToleranceMs) + HitToleranceMs; } }

    protected override void BeginGame()
    {
        _calibrating = false;
        _judgments = new Judgment[_song.Melody.Length];
        _musicStep = _nextJudgment = 0;
        ResetScore();
        Status.Text = "曲に合わせて、右端が光るタイミングを待ってください。";
        _clock.Restart();
        Advance();
        GameTimer.Start();
    }

    protected override void Advance()
    {
        long now = _clock.ElapsedMilliseconds;
        if (_calibrating)
        {
            AdvanceCalibration(now);
            return;
        }
        PlayDueMusic(now);
        JudgeExpired(now);
        if (now >= IntroMs + _song.Melody.Length * BeatMs + StepMs)
        {
            DrawGuides(Guide);
            StopGame("曲が終わりました。選曲して「再挑戦」を押すと、続けて遊べます。", true);
            return;
        }
        DrawLights(now);
    }

    protected override void PressPad(int pad)
    {
        long now = _clock.ElapsedMilliseconds;
        if (_calibrating)
        {
            RecordCalibrationPress(pad, now);
            return;
        }
        JudgeExpired(now);
        if (_nextJudgment >= _song.Melody.Length)
            return;

        int beat = _nextJudgment;
        long timeAtTarget = now - ArrivalTime(beat);
        if (_song.Melody[beat] == 0 || timeAtTarget < HitStartMs || _judgments[beat] != Judgment.Pending)
        {
            _strays++;
            Status.Text = "空振り。曲と黄色の合図に合わせて押してください。";
        }
        else if (pad == TargetPad(beat))
        {
            _judgments[beat] = Judgment.Hit;
            _hits++;
            Status.Text = "ヒット！";
        }
        else
        {
            MarkMiss(beat);
            Status.Text = "ミス。黄色に光った段の右端を押してください。";
        }
        UpdateScore();
        DrawLights(now);
    }

    void JudgeExpired(long now)
    {
        while (_nextJudgment < _song.Melody.Length && now >= ArrivalTime(_nextJudgment) + HitEndMs)
        {
            if (_song.Melody[_nextJudgment] != 0 && _judgments[_nextJudgment] == Judgment.Pending)
            {
                MarkMiss(_nextJudgment);
                Status.Text = "ミス。次の光に合わせてください。";
                UpdateScore();
            }
            _nextJudgment++;
        }
    }

    void MarkMiss(int beat)
    {
        _judgments[beat] = Judgment.Miss;
        _misses++;
    }

    void ResetScore()
    {
        _hits = _misses = _strays = 0;
        UpdateScore();
    }

    void UpdateScore()
    {
        Score.Text = "ヒット " + _hits + " / " + _song.TargetCount + "　｜　ミス " + _misses + "　｜　空振り " + _strays;
    }

    int ArrivalTime(int beat)
    {
        return IntroMs + beat * BeatMs;
    }

    int TargetPad(int beat)
    {
        return _song.Melody[beat] >= 72 ? Columns - 1 : FlkeyPads.Count - 1;
    }

    void PrepareGuides(Color color)
    {
        Array.Clear(_lights, 0, _lights.Length);
        _lights[Columns - 1] = color;
        _lights[FlkeyPads.Count - 1] = color;
    }

    void DrawGuides(Color color)
    {
        PrepareGuides(color);
        Pads.SetFrame(_lights);
    }

    void DrawLights(long now)
    {
        PrepareGuides(Guide);
        for (int beat = _nextJudgment; beat < _song.Melody.Length; beat++)
        {
            long elapsed = now - ArrivalTime(beat);
            if (elapsed < -TravelMs)
                break;
            if (_song.Melody[beat] == 0)
                continue;

            int endPad = TargetPad(beat);
            if (elapsed < 0)
            {
                int columnsLeft = (int)((-elapsed + StepMs - 1) / StepMs);
                _lights[endPad - columnsLeft] = Traveling;
            }
            else
            {
                switch (_judgments[beat])
                {
                    case Judgment.Hit: _lights[endPad] = Hit; break;
                    case Judgment.Miss: _lights[endPad] = Miss; break;
                    default: _lights[endPad] = Target; break;
                }
            }
        }
        Pads.SetFrame(_lights);
    }

    void BeginCalibration()
    {
        _calibrating = true;
        _sampleCount = 0;
        Status.Text = "青い光が右端に着いて黄色に変わる瞬間に、右端のどちらかを押してください。";
        _cueShownAt = -1;
        _cueAudioQueued = _cueLit = _cueAccepted = false;
        _nextCue = CalibrationIntervalMs;
        DrawGuides(Guide);
        _clock.Restart();
        GameTimer.Start();
    }

    void AdvanceCalibration(long now)
    {
        if (now >= CalibrationLimitMs)
        {
            DrawGuides(Guide);
            StopGame("45秒以内に7回測定できませんでした。「校正」でやり直せます。", true);
            return;
        }

        if (_cueLit && now - _cueShownAt >= CalibrationFlashMs)
            _cueLit = false;

        long lateBy = now - _nextCue;
        if (lateBy >= CalibrationFlashMs)
        {
            // Skip expired flashes if the message loop stalled, keeping the original beat grid.
            long skipped = (lateBy + CalibrationIntervalMs - CalibrationFlashMs) / CalibrationIntervalMs;
            _nextCue += skipped * CalibrationIntervalMs;
            _cueAudioQueued = false;
        }

        if (!_cueAudioQueued && now + AudioLeadMs >= _nextCue)
        {
            Audio.Note(Piano.PadGameChannel, 79, 105, 100);
            _cueAudioQueued = true;
        }
        long untilCue = _nextCue - now;
        bool arrived = untilCue <= 0;
        PrepareGuides(arrived || _cueLit ? Target : Guide);
        if (!arrived && untilCue <= CalibrationTravelMs)
        {
            int columnsLeft = (int)((untilCue + CalibrationColumnMs - 1) / CalibrationColumnMs);
            int column = Columns - 1 - columnsLeft;
            _lights[column] = Traveling;
            _lights[Columns + column] = Traveling;
        }

        Pads.SetFrame(_lights);
        if (arrived)
        {
            _cueShownAt = _clock.ElapsedMilliseconds;
            _cueLit = true;
            _cueAccepted = false;
            _nextCue += CalibrationIntervalMs;
            _cueAudioQueued = false;
        }
    }

    void RecordCalibrationPress(int pad, long now)
    {
        if (_cueShownAt < 0 || _cueAccepted || (pad != Columns - 1 && pad != FlkeyPads.Count - 1))
            return;

        long delay = now - _cueShownAt;
        if (delay < 0 || delay >= MaxDelayMs || now >= CalibrationLimitMs)
            return;

        _cueAccepted = true;
        _samples[_sampleCount++] = (int)delay;
        if (_sampleCount < CalibrationSamples)
        {
            Status.Text = "測定 " + _sampleCount + " / " + CalibrationSamples + "。次の合図を待ってください。";
            return;
        }

        Array.Sort(_samples);
        int median = _samples[CalibrationSamples / 2];
        _delayMs = median;
        bool saved = SaveDelay(median);
        DrawGuides(Guide);
        StopGame("校正完了。反応の遅延 " + median + " ms を判定に反映します。" +
            (saved ? "" : " 次回起動用の保存に失敗しました。"), true);
    }

    static int? LoadDelay(string path)
    {
        try
        {
            int delay;
            return int.TryParse(File.ReadAllText(path), out delay) && delay >= 0 && delay < MaxDelayMs
                ? (int?)delay : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    bool SaveDelay(int delay)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_calibrationPath));
            File.WriteAllText(_calibrationPath, delay.ToString());
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    void PlayDueMusic(long now)
    {
        while (_musicStep < CountInSteps + _song.Melody.Length * 2 && now + AudioLeadMs >= _musicStep * StepMs)
        {
            // If the window was stalled, skip outdated notes instead of playing them together.
            if (now < (_musicStep + 1) * StepMs - AudioLeadMs)
                PlayMusicStep(_musicStep - CountInSteps);
            _musicStep++;
        }
    }

    void PlayMusicStep(int step)
    {
        if (step < 0)
        {
            int note = _song.Chords[0].Root + (step % 2 == 0 ? 0 : 7);
            Audio.Note(Piano.PadGameChannel, note, 68, 135);
            return;
        }

        int beat = step / 2;
        RhythmSong.Chord chord = _song.Chords[beat / 4];
        int root = chord.Root;
        if (step % 2 == 0)
        {
            Audio.Note(Piano.PadGameChannel, root + (beat % 2) * 7, 70, 175);
            int note = _song.Melody[beat];
            if (note != 0)
                Audio.Note(Piano.PadGameChannel, note, 96, 180);
        }
        else
        {
            Audio.Note(Piano.PadGameChannel, root + 12 + chord.Third, 55, 145);
            Audio.Note(Piano.PadGameChannel, root + 19, 53, 145);
        }
    }
}
