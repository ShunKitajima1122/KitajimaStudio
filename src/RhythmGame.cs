using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

sealed class RhythmGame : PadGameWindow
{
    enum Judgment { Pending, Perfect, Great, Good, Miss }

    const int Columns = FlkeyPads.Count / 2;
    const int CountInSteps = 8;
    const double PerfectWindowMs = 41.67;
    const double GreatWindowMs = 83.33;
    const double GoodWindowMs = 108.3;
    const double MissWindowMs = 125;
    const int CalibrationSamples = 7;
    const int CalibrationIntervalMs = 500;
    const int CalibrationFlashMs = 125;
    const int CalibrationColumnMs = 50;
    const int CalibrationTravelMs = (Columns - 1) * CalibrationColumnMs;
    const int CalibrationLimitMs = 45000;
    const int MaxDelayMs = 400;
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
    readonly int[] _results = new int[(int)Judgment.Miss + 1];
    int _strays;

    public RhythmGame(Func<string> findKeyboard, Piano piano)
        : base("リズムゲーム", "右端が黄色に変わるタイミングに合わせて、その段の右端を押してください。", findKeyboard, piano, 42)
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
        if (_calibrating)
        {
            AdvanceCalibration(_clock.ElapsedMilliseconds);
            return;
        }
        double now = _clock.Elapsed.TotalMilliseconds;
        PlayDueMusic(now);
        JudgeExpired(now);
        if (now >= IntroMs + _song.Melody.Length * BeatMs + StepMs)
        {
            DrawGuides(Guide);
            StopGame("曲が終わりました。" + Environment.NewLine +
                "PERFECT " + _results[(int)Judgment.Perfect] + "　GREAT " + _results[(int)Judgment.Great] +
                "　GOOD " + _results[(int)Judgment.Good] + "　MISS " + _results[(int)Judgment.Miss], true);
            return;
        }
        DrawLights(now);
    }

    protected override void PressPad(int pad)
    {
        if (_calibrating)
            RecordCalibrationPress(pad, _clock.ElapsedMilliseconds);
        else
            JudgePress(pad, _clock.Elapsed.TotalMilliseconds);
    }

    void JudgePress(int pad, double now)
    {
        JudgeExpired(now);
        if (_nextJudgment >= _song.Melody.Length)
            return;

        int beat = _nextJudgment;
        int center = JudgmentTime(beat);
        if (_song.Melody[beat] == 0 || now < center - MissWindowMs || _judgments[beat] != Judgment.Pending)
        {
            _strays++;
            Status.Text = "空振り。曲と黄色の合図に合わせて押してください。";
            UpdateScore();
        }
        else
        {
            Judgment result = pad == TargetPad(beat) ? Grade(now, center) : Judgment.Miss;
            RecordJudgment(beat, result);
        }
        DrawLights(now);
    }

    static Judgment Grade(double now, int center)
    {
        if (WithinWindow(now, center, PerfectWindowMs))
            return Judgment.Perfect;
        if (WithinWindow(now, center, GreatWindowMs))
            return Judgment.Great;
        if (WithinWindow(now, center, GoodWindowMs))
            return Judgment.Good;
        return Judgment.Miss;
    }

    static bool WithinWindow(double now, int center, double radius)
    {
        return now >= center - radius && now <= center + radius;
    }

    int JudgmentTime(int beat)
    {
        return ArrivalTime(beat) + _delayMs.GetValueOrDefault();
    }

    void JudgeExpired(double now)
    {
        while (_nextJudgment < _song.Melody.Length && now > JudgmentTime(_nextJudgment) + MissWindowMs)
        {
            if (_song.Melody[_nextJudgment] != 0 && _judgments[_nextJudgment] == Judgment.Pending)
                RecordJudgment(_nextJudgment, Judgment.Miss);
            _nextJudgment++;
        }
    }

    void RecordJudgment(int beat, Judgment result)
    {
        _judgments[beat] = result;
        _results[(int)result]++;
        Status.Text = result.ToString().ToUpperInvariant();
        UpdateScore();
    }

    void ResetScore()
    {
        Array.Clear(_results, 0, _results.Length);
        _strays = 0;
        UpdateScore();
    }

    void UpdateScore()
    {
        int hits = _results[(int)Judgment.Perfect] + _results[(int)Judgment.Great] + _results[(int)Judgment.Good];
        Score.Text = "ヒット " + hits + " / " + _song.TargetCount + "　｜　MISS " + _results[(int)Judgment.Miss] + "　｜　空振り " + _strays;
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

    void DrawLights(double now)
    {
        PrepareGuides(Guide);
        for (int beat = _nextJudgment; beat < _song.Melody.Length; beat++)
        {
            double elapsed = now - ArrivalTime(beat);
            if (elapsed < -TravelMs)
                break;
            if (_song.Melody[beat] == 0 || elapsed >= BeatMs)
                continue;

            int endPad = TargetPad(beat);
            if (elapsed < 0)
            {
                int columnsLeft = (int)Math.Ceiling(-elapsed / StepMs);
                _lights[endPad - columnsLeft] = Traveling;
            }
            else
            {
                switch (_judgments[beat])
                {
                    case Judgment.Pending: _lights[endPad] = Target; break;
                    case Judgment.Miss: _lights[endPad] = Miss; break;
                    default: _lights[endPad] = Hit; break;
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

    void PlayDueMusic(double now)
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
