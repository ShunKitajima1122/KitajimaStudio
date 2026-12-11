using System;

sealed class HallReverb
{
    static readonly int[] DelaySamples =
    {
        1103, 1237, 1399, 1543, 1697, 1871, 2029, 2203,
        2351, 2539, 2741, 2939, 3137, 3359, 3583, 3821
    };
    static readonly int[] LeftSigns =
    {
        1, 1, -1, -1, 1, 1, -1, -1, -1, -1, 1, 1, -1, -1, 1, 1
    };
    static readonly int[] RightSigns =
    {
        1, -1, -1, 1, -1, 1, 1, -1, 1, -1, -1, 1, -1, 1, 1, -1
    };
    readonly FeedbackLine[] _lines = new FeedbackLine[DelaySamples.Length];
    readonly Diffuser[] _diffusers =
    {
        new Diffuser(149, .66), new Diffuser(233, -.61),
        new Diffuser(347, .56), new Diffuser(503, -.50)
    };
    readonly double[] _predelay;
    readonly double[] _send;
    readonly double[] _out = new double[DelaySamples.Length];
    readonly int _tailLength;
    readonly double _outputDamping;
    int _tailFrames, _predelayIndex;
    bool _fed;
    double _inputLow, _leftLow, _rightLow;

    public HallReverb(int sampleRate, int blockSize, double roomScale = 1,
        double decaySeconds = 3.4, double damping = .43, int predelayMs = 18)
    {
        _send = new double[blockSize];
        _predelay = new double[sampleRate * predelayMs / 1000];
        _tailLength = (int)(sampleRate * (decaySeconds + 2.6));
        _outputDamping = damping + .09;
        for (int i = 0; i < _lines.Length; i++)
            _lines[i] = new FeedbackLine((int)(DelaySamples[i] * roomScale), sampleRate, decaySeconds, damping);
    }

    public void Send(int frame, double signal)
    {
        _send[frame] += signal;
        _fed |= signal != 0;
    }

    public void MixInto(double[] left, double[] right)
    {
        if (_fed)
            _tailFrames = _tailLength;
        if (_tailFrames <= 0)
            return;

        for (int frame = 0; frame < _send.Length; frame++)
        {
            double input = _predelay[_predelayIndex];
            _predelay[_predelayIndex] = _send[frame];
            if (++_predelayIndex == _predelay.Length)
                _predelayIndex = 0;
            _send[frame] = 0;
            _inputLow += .012 * (input - _inputLow);
            input -= _inputLow;
            foreach (Diffuser diffuser in _diffusers)
                input = diffuser.Process(input);

            double sum = 0, leftReflection = 0, rightReflection = 0;
            for (int i = 0; i < _lines.Length; i++)
            {
                double reflection = _out[i] = _lines[i].Read();
                sum += reflection;
                leftReflection += reflection * LeftSigns[i];
                rightReflection += reflection * RightSigns[i];
            }
            // The Householder feedback matrix scatters each return into the other delays.
            double reflected = 2 * sum / _lines.Length;
            for (int i = 0; i < _lines.Length; i++)
                _lines[i].Write((i % 2 == 0 ? input : -input) + reflected - _out[i]);

            _leftLow += _outputDamping * (leftReflection - _leftLow);
            _rightLow += _outputDamping * (rightReflection - _rightLow);
            left[frame] += .16 * _leftLow;
            right[frame] += .16 * _rightLow;
        }

        _fed = false;
        _tailFrames -= _send.Length;
        if (_tailFrames <= 0)
            Clear();
    }

    public void Clear()
    {
        Array.Clear(_send, 0, _send.Length);
        Array.Clear(_predelay, 0, _predelay.Length);
        _predelayIndex = 0;
        foreach (FeedbackLine line in _lines)
            line.Clear();
        foreach (Diffuser diffuser in _diffusers)
            diffuser.Clear();
        _inputLow = _leftLow = _rightLow = 0;
        _tailFrames = 0;
        _fed = false;
    }

    sealed class FeedbackLine
    {
        readonly double[] _delay;
        readonly double _gain, _damping;
        int _index;
        double _low;

        public FeedbackLine(int length, int sampleRate, double decaySeconds, double damping)
        {
            _delay = new double[length];
            _gain = Math.Pow(.001, length / (decaySeconds * sampleRate));
            _damping = damping;
        }

        public double Read()
        {
            _low += _damping * (_delay[_index] - _low);
            return _low;
        }

        public void Write(double value)
        {
            _delay[_index] = value * _gain;
            if (++_index == _delay.Length)
                _index = 0;
        }

        public void Clear()
        {
            Array.Clear(_delay, 0, _delay.Length);
            _index = 0;
            _low = 0;
        }
    }

    sealed class Diffuser
    {
        readonly double[] _delay;
        readonly double _gain;
        int _index;

        public Diffuser(int length, double gain)
        {
            _delay = new double[length];
            _gain = gain;
        }

        public double Process(double input)
        {
            double output = _delay[_index] - _gain * input;
            _delay[_index] = input + _gain * output;
            if (++_index == _delay.Length)
                _index = 0;
            return output;
        }

        public void Clear()
        {
            Array.Clear(_delay, 0, _delay.Length);
            _index = 0;
        }
    }
}
