using System;

sealed class CavernReverb
{
    const int Lines = 8;
    const double DecaySeconds = 2.7;
    static readonly int[] DelaySamples = { 1327, 1613, 1877, 2131, 2399, 2693, 2969, 3253 };
    readonly FeedbackLine[] _lines = new FeedbackLine[Lines];
    readonly Diffuser[] _diffusers = { new Diffuser(167, .64), new Diffuser(293, -.60), new Diffuser(421, .55) };
    readonly double[] _send;
    readonly double[] _out = new double[Lines];
    readonly int _tailLength;
    int _tailFrames;
    bool _fed;
    double _inputLow, _leftLow, _rightLow;

    public CavernReverb(int sampleRate, int blockSize)
    {
        _send = new double[blockSize];
        _tailLength = sampleRate * 5;
        for (int i = 0; i < _lines.Length; i++)
            _lines[i] = new FeedbackLine(DelaySamples[i], sampleRate);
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
            double input = _send[frame];
            _send[frame] = 0;
            _inputLow += .017 * (input - _inputLow);
            input -= _inputLow;
            foreach (Diffuser diffuser in _diffusers)
                input = diffuser.Process(input);

            double sum = 0;
            for (int i = 0; i < _lines.Length; i++)
            {
                _out[i] = _lines[i].Read();
                sum += _out[i];
            }
            // The Householder feedback matrix scatters each return into all eight delays.
            double reflected = 2 * sum / Lines;
            for (int i = 0; i < _lines.Length; i++)
                _lines[i].Write((i % 2 == 0 ? input : -input) + reflected - _out[i]);

            double leftReflection = _out[0] + _out[1] - _out[2] - _out[3] + _out[4] + _out[5] - _out[6] - _out[7];
            double rightReflection = _out[0] - _out[1] - _out[2] + _out[3] + _out[4] - _out[5] - _out[6] + _out[7];
            _leftLow += .34 * (leftReflection - _leftLow);
            _rightLow += .34 * (rightReflection - _rightLow);
            left[frame] += .32 * _leftLow;
            right[frame] += .32 * _rightLow;
        }

        _fed = false;
        _tailFrames -= _send.Length;
        if (_tailFrames <= 0)
            Clear();
    }

    public void Clear()
    {
        Array.Clear(_send, 0, _send.Length);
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
        readonly double _gain;
        int _index;
        double _low;

        public FeedbackLine(int length, int sampleRate)
        {
            _delay = new double[length];
            _gain = Math.Pow(.001, length / (DecaySeconds * sampleRate));
        }

        public double Read()
        {
            _low += .23 * (_delay[_index] - _low);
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
