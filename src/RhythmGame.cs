using System;
using System.Diagnostics;
using System.Drawing;

sealed class RhythmGame : PadGameWindow
{
    enum Judgment { Pending, Hit, Miss }

    const int Columns = FlkeyPads.Count / 2;
    const int BeatMs = 500; // 120 BPM
    const int StepMs = BeatMs / 2;
    const int CountInSteps = 8;
    const int IntroMs = CountInSteps * StepMs;
    const int TravelMs = (Columns - 1) * StepMs;
    const int HitWindowMs = 200;
    const int AudioLeadMs = 60; // The piano mixer queues seven 10 ms buffers.
    static readonly Color Traveling = Color.FromArgb(0, 105, 255);
    static readonly Color Target = Color.FromArgb(255, 180, 0);
    static readonly Color Hit = Color.FromArgb(0, 210, 40);
    static readonly Color Miss = Color.FromArgb(255, 0, 0);

    // Original twelve-bar piano tune. Each group is a bar, and 0 is a rest.
    static readonly int[] Melody =
    {
        67, 72, 76, 74,   69, 72, 76,  0,
        65, 69, 72, 77,   74, 71, 67,  0,
        72, 74, 76, 79,   76, 72, 69,  0,
        69, 72, 77, 76,   74, 71, 67, 71,
        72, 76, 79, 76,   74, 72, 69, 72,
        65, 69, 72, 74,   71, 74, 72,  0
    };
    static readonly int[] Bass = { 48, 45, 41, 43, 48, 45, 41, 43, 48, 45, 41, 43 };
    static readonly int TargetCount = Array.FindAll(Melody, note => note != 0).Length;

    readonly Stopwatch _clock = new Stopwatch();
    readonly Judgment[] _judgments = new Judgment[Melody.Length];
    readonly Color[] _lights = new Color[FlkeyPads.Count];
    int _musicStep;
    int _nextJudgment;
    int _hits;
    int _misses;
    int _strays;

    public RhythmGame(Func<string> findKeyboard, Piano piano)
        : base("リズムゲーム", "光が右端で黄色になったら、その段の一番右のパッドを押してください。", findKeyboard, piano)
    {
        GameTimer.Interval = 10;
        UpdateScore();
    }

    protected override void BeginGame()
    {
        Array.Clear(_judgments, 0, _judgments.Length);
        _musicStep = _nextJudgment = _hits = _misses = _strays = 0;
        UpdateScore();
        Status.Text = "曲に合わせて、右端が光るタイミングを待ってください。";
        _clock.Restart();
        Advance();
        GameTimer.Start();
    }

    protected override void Advance()
    {
        long now = _clock.ElapsedMilliseconds;
        PlayDueMusic(now);
        JudgeExpired(now);
        if (now >= IntroMs + Melody.Length * BeatMs + StepMs)
        {
            StopGame("曲が終わりました。もう一度遊ぶには「再挑戦」を押してください。");
            return;
        }
        DrawLights(now);
    }

    protected override void PressPad(int pad)
    {
        long now = _clock.ElapsedMilliseconds;
        JudgeExpired(now);
        if (_nextJudgment >= Melody.Length)
            return;

        int beat = _nextJudgment;
        long timeAtTarget = now - ArrivalTime(beat);
        if (Melody[beat] == 0 || timeAtTarget < 0 || _judgments[beat] != Judgment.Pending)
        {
            _strays++;
            Status.Text = "空振り。右端が黄色になってから押してください。";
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
        while (_nextJudgment < Melody.Length && now >= ArrivalTime(_nextJudgment) + HitWindowMs)
        {
            if (Melody[_nextJudgment] != 0 && _judgments[_nextJudgment] == Judgment.Pending)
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

    void UpdateScore()
    {
        Score.Text = "ヒット " + _hits + " / " + TargetCount + "　｜　ミス " + _misses + "　｜　空振り " + _strays;
    }

    static int ArrivalTime(int beat)
    {
        return IntroMs + beat * BeatMs;
    }

    static int TargetPad(int beat)
    {
        return Melody[beat] >= 72 ? Columns - 1 : FlkeyPads.Count - 1;
    }

    void DrawLights(long now)
    {
        Array.Clear(_lights, 0, _lights.Length);
        for (int beat = _nextJudgment; beat < Melody.Length; beat++)
        {
            long elapsed = now - ArrivalTime(beat);
            if (elapsed < -TravelMs)
                break;
            if (Melody[beat] == 0)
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

    void PlayDueMusic(long now)
    {
        while (_musicStep < CountInSteps + Melody.Length * 2 && now + AudioLeadMs >= _musicStep * StepMs)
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
            int note = step % 2 == 0 ? 48 : 55;
            Audio.Note(Piano.PadGameChannel, note, 68, 135);
            return;
        }

        int beat = step / 2;
        int root = Bass[beat / 4];
        if (step % 2 == 0)
        {
            Audio.Note(Piano.PadGameChannel, root + (beat % 2) * 7, 70, 175);
            int note = Melody[beat];
            if (note != 0)
                Audio.Note(Piano.PadGameChannel, note, 96, 180);
        }
        else
        {
            Audio.Note(Piano.PadGameChannel, root + (root == 45 ? 15 : 16), 55, 145);
            Audio.Note(Piano.PadGameChannel, root + 19, 53, 145);
        }
    }
}
