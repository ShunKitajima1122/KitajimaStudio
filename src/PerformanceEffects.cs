using System;

enum EffectKind : byte
{
    Hall,
    Room,
    Plate,
    Echo,
    Chorus,
    Off
}

sealed class PerformanceEffects
{
    readonly HallReverb[] _reverbs;
    readonly StereoDelay _echo, _chorus;

    public PerformanceEffects(int rate, int frames)
    {
        _reverbs = new[]
        {
            new HallReverb(rate, frames),
            new HallReverb(rate, frames, .52, 1.1, .41, 5),
            new HallReverb(rate, frames, .68, 2.4, .58, 10)
        };
        _echo = new StereoDelay(rate, frames, chorus: false);
        _chorus = new StereoDelay(rate, frames, chorus: true);
    }

    public void Send(EffectKind effect, int frame, double signal)
    {
        switch (effect)
        {
            case EffectKind.Hall:
            case EffectKind.Room:
            case EffectKind.Plate:
                _reverbs[(int)effect].Send(frame, signal);
                break;
            case EffectKind.Echo:
                _echo.Send(frame, signal);
                break;
            case EffectKind.Chorus:
                _chorus.Send(frame, signal);
                break;
        }
    }

    public void MixInto(double[] left, double[] right)
    {
        foreach (HallReverb reverb in _reverbs)
            reverb.MixInto(left, right);
        _echo.MixInto(left, right);
        _chorus.MixInto(left, right);
    }

    public void Clear()
    {
        foreach (HallReverb reverb in _reverbs)
            reverb.Clear();
        _echo.Clear();
        _chorus.Clear();
    }

    sealed class StereoDelay
    {
        readonly double[] _history, _send;
        readonly int _rate, _tailLength;
        readonly bool _chorus;
        readonly int _echoLeft, _echoRight;
        readonly double[] _chorusSweep;
        int _position, _tail, _phase;
        bool _fed;

        public StereoDelay(int rate, int frames, bool chorus)
        {
            _rate = rate;
            _chorus = chorus;
            _history = new double[chorus ? rate / 20 : rate / 2];
            _send = new double[frames];
            _tailLength = chorus ? rate / 20 : rate * 3;
            _echoLeft = rate * 280 / 1000;
            _echoRight = rate * 410 / 1000;
            _chorusSweep = new double[chorus ? 2048 : 0];
            for (int i = 0; i < _chorusSweep.Length; i++)
                _chorusSweep[i] = Math.Sin(2 * Math.PI * i / _chorusSweep.Length);
        }

        public void Send(int frame, double signal)
        {
            _send[frame] += signal;
            _fed |= signal != 0;
        }

        public void MixInto(double[] left, double[] right)
        {
            if (_fed)
                _tail = _tailLength;
            if (_tail <= 0)
                return;

            for (int frame = 0; frame < _send.Length; frame++)
            {
                double l, r, feedback = 0;
                if (_chorus)
                {
                    double sweep = _chorusSweep[_phase * _chorusSweep.Length / (_rate * 2)];
                    l = ReadFractional(_rate * (.016 + .004 * sweep));
                    r = ReadFractional(_rate * (.020 - .005 * sweep));
                    if (++_phase == _rate * 2)
                        _phase = 0;
                }
                else
                {
                    l = _history[AtDelay(_echoLeft)];
                    r = _history[AtDelay(_echoRight)];
                    feedback = .26 * (l + r);
                }

                left[frame] += .47 * l;
                right[frame] += .47 * r;
                _history[_position] = _send[frame] + feedback;
                _send[frame] = 0;
                if (++_position == _history.Length)
                    _position = 0;
            }
            _fed = false;
            _tail -= _send.Length;
            if (_tail <= 0)
                Clear();
        }

        int AtDelay(int delay)
        {
            int index = _position - delay;
            return index < 0 ? index + _history.Length : index;
        }

        double ReadFractional(double delay)
        {
            int samples = (int)delay;
            double a = _history[AtDelay(samples)];
            return a + (_history[AtDelay(samples + 1)] - a) * (delay - samples);
        }

        public void Clear()
        {
            Array.Clear(_history, 0, _history.Length);
            Array.Clear(_send, 0, _send.Length);
            _position = _tail = _phase = 0;
            _fed = false;
        }
    }
}
