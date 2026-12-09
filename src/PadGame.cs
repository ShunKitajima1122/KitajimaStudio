using System;
using System.Collections.Generic;
using System.Drawing;

sealed class PadGame : PadGameWindow
{
    enum Phase { BeforeRound, ShowingPad, BetweenPads, Answering, Missed }

    static readonly Color Cue = Color.FromArgb(0, 88, 255);
    static readonly Color Correct = Color.FromArgb(0, 210, 40);
    static readonly Color Wrong = Color.FromArgb(255, 0, 0);
    const int FirstPadNote = 60;
    const int PadNoteVelocity = 94;
    const int PadNoteHold = 125;
    readonly Random _random = new Random();
    readonly List<int> _sequence = new List<int>();
    Phase _phase;
    int _shown;
    int _answered;
    int _cleared;
    int _lit = -1;

    public PadGame(Func<string> findKeyboard, Piano piano)
        : base("記憶力テスト", "FLkey のパッドが光った順に、同じパッドを押してください。", findKeyboard, piano)
    {
        UpdateScore();
    }

    protected override void BeginGame()
    {
        _lit = -1;
        _cleared = 0;
        NextRound();
    }

    void NextRound()
    {
        _sequence.Clear();
        for (int i = 0; i <= _cleared; i++)
            _sequence.Add(_random.Next(FlkeyPads.Count));
        _shown = 0;
        _answered = 0;
        UpdateScore();
        Status.Text = "光る順番を覚えてください。";
        After(Phase.BeforeRound, 650);
    }

    void UpdateScore()
    {
        Score.Text = _sequence.Count == 0 ? "クリア 0" : "ラウンド " + _sequence.Count + "　｜　クリア " + _cleared;
    }

    void After(Phase phase, int milliseconds)
    {
        _phase = phase;
        GameTimer.Stop();
        GameTimer.Interval = milliseconds;
        GameTimer.Start();
    }

    protected override void Advance()
    {
        GameTimer.Stop();
        SetLight(-1, Color.Black);
        switch (_phase)
        {
            case Phase.BeforeRound:
            case Phase.BetweenPads:
                PlayPad(_sequence[_shown++], Cue);
                After(Phase.ShowingPad, Math.Max(250, 500 - (_sequence.Count - 1) * 18));
                break;
            case Phase.ShowingPad:
                if (_shown < _sequence.Count)
                    After(Phase.BetweenPads, 200);
                else
                {
                    _phase = Phase.Answering;
                    ShowAnswerProgress();
                }
                break;
            case Phase.Answering:
                if (_answered == _sequence.Count)
                    NextRound();
                break;
            case Phase.Missed:
                StopGame("テスト終了。クリアしたラウンドは " + _cleared + " です。");
                break;
        }
    }

    protected override void PressPad(int pad)
    {
        if (_phase != Phase.Answering || _answered == _sequence.Count)
            return;

        if (pad != _sequence[_answered])
        {
            SetLight(pad, Wrong);
            Audio.Clear(Piano.PadGameChannel, false);
            Audio.Note(Piano.PadGameChannel, 43, 94, 220);
            Audio.Note(Piano.PadGameChannel, 44, 86, 220);
            Status.Text = "順番が違います。";
            After(Phase.Missed, 550);
            return;
        }

        PlayPad(pad, Correct);
        _answered++;
        if (_answered == _sequence.Count)
        {
            _cleared++;
            UpdateScore();
            Status.Text = "正解！ 次は1つ長い新しい順番です。";
            After(Phase.Answering, 450);
        }
        else
        {
            ShowAnswerProgress();
            After(Phase.Answering, 150);
        }
    }

    void ShowAnswerProgress()
    {
        Status.Text = "同じ順に押してください。  " + _answered + " / " + _sequence.Count;
    }

    void PlayPad(int pad, Color color)
    {
        SetLight(pad, color);
        Audio.Note(Piano.PadGameChannel, FirstPadNote + pad, PadNoteVelocity, PadNoteHold);
    }

    void SetLight(int pad, Color color)
    {
        if (_lit >= 0)
            Pads.SetColor(_lit, Color.Black);
        _lit = pad;
        if (pad >= 0)
            Pads.SetColor(pad, color);
    }
}
