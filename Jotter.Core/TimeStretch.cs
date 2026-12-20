namespace Jotter.Core;

/// <summary>
/// Changes the playback speed of audio without changing its pitch (WSOLA: short overlapping windows are taken from the input
/// at a faster or slower pace and joined where the waveforms match best). Works on interleaved float samples and pulls its
/// input on demand, so it can sit between a decoder and the sound output.
/// </summary>
public sealed class TimeStretcher
{
    /// <summary>Reads up to count interleaved samples into buffer at offset; returns how many were read, 0 at the end.</summary>
    public delegate int Source(float[] buffer, int offset, int count);

    readonly Source source;
    readonly int channels, window, hop, search;
    readonly float[] hann;
    readonly float[] tail;              // second half of the last window, still to be overlapped (hop frames)
    float[] input = new float[1 << 16]; // interleaved input, input[0] is frame inputStart
    long inputStart;                    // absolute frame index of input[0]
    int inputFrames;                    // frames held in input
    bool sourceEnded;
    long inputTotal = -1;               // total frames of the source, known once it ended
    double analysis;                    // where the next window should start (absolute frame, fractional)
    long previous = -1;                 // where the last window started; -1 before the first one
    float[] ready = [];                 // finished output not yet handed out
    int readyPos, readyCount;
    double speed = 1;

    /// <summary>1 = original speed, 2 = twice as fast. Limited to 0.5 … 3.</summary>
    public double Speed { get => speed; set => speed = Math.Clamp(value, 0.5, 3); }

    public TimeStretcher(int sampleRate, int channels, Source source)
    {
        if (sampleRate <= 0 || channels <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        this.source = source; this.channels = channels;
        hop = Math.Max(16, sampleRate * 20 / 1000);   // 20 ms steps, 40 ms windows: good for speech
        window = hop * 2;
        search = Math.Max(8, sampleRate * 12 / 1000);
        hann = new float[window];
        for (int i = 0; i < window; i++) hann[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / window));   // periodic: overlapping halves add up to 1
        tail = new float[hop * channels];
        ready = new float[hop * channels];
    }

    /// <summary>Forgets everything buffered; call after the source jumped to another position.</summary>
    public void Reset()
    {
        inputStart = 0; inputFrames = 0; sourceEnded = false; inputTotal = -1;
        analysis = 0; previous = -1; readyPos = readyCount = 0;
        Array.Clear(tail);
    }

    /// <summary>Fills buffer with stretched samples; returns less than count (finally 0) only at the end of the source.</summary>
    public int Read(float[] buffer, int offset, int count)
    {
        int done = 0;
        while (done < count)
        {
            if (readyPos == readyCount && !Produce()) break;
            int n = Math.Min(count - done, readyCount - readyPos);
            Array.Copy(ready, readyPos, buffer, offset + done, n);
            readyPos += n; done += n;
        }
        return done;
    }

    /// <summary>Makes sure the input holds frames up to (not including) the absolute frame "until"; missing ones at the end are silence.</summary>
    void Fill(long until)
    {
        int need = (int)(until - inputStart);
        if (need > input.Length / channels) Array.Resize(ref input, Math.Max(input.Length * 2, need * channels));
        while (inputFrames < need && !sourceEnded)
        {
            int want = (need - inputFrames) * channels;
            int got = source(input, inputFrames * channels, want);
            if (got <= 0) { sourceEnded = true; inputTotal = inputStart + inputFrames; break; }
            inputFrames += got / channels;
        }
        if (inputFrames < need)
        {
            Array.Clear(input, inputFrames * channels, (need - inputFrames) * channels);
            inputFrames = need;
        }
    }

    /// <summary>Drops input that no later window can need.</summary>
    void Trim(long keepFrom)
    {
        int drop = (int)Math.Min(inputFrames, Math.Max(0, keepFrom - inputStart));
        if (drop <= 0) return;
        Array.Copy(input, drop * channels, input, 0, (inputFrames - drop) * channels);
        inputStart += drop; inputFrames -= drop;
    }

    /// <summary>Loudness of one frame (all channels mixed), for comparing waveforms.</summary>
    float Mono(long frame)
    {
        int i = (int)(frame - inputStart) * channels;
        float s = input[i];
        for (int c = 1; c < channels; c++) s += input[i + c];
        return s;
    }

    /// <summary>Adds one window to the output: hop finished frames go to "ready". False at the end of the source.</summary>
    bool Produce()
    {
        long target = (long)Math.Round(analysis);
        if (inputTotal >= 0 && target >= inputTotal) return false;
        long natural = previous < 0 ? target : previous + hop;   // where the input would continue without any speed change
        Fill(Math.Max(target + search, natural) + window);
        if (inputTotal >= 0 && target >= inputTotal) return false;   // the end was only found while filling

        long chosen = target;
        if (previous >= 0 && natural != target)
        {
            // The window that continues the last one best: compare each candidate with the natural continuation.
            double best = double.NegativeInfinity;
            long lo = Math.Max(inputStart, target - search), hi = target + search;
            for (long cand = lo; cand <= hi; cand++)
            {
                double dot = 0, energy = 1e-9;
                for (int i = 0; i < hop; i += 2)
                {
                    float a = Mono(natural + i), b = Mono(cand + i);
                    dot += a * b; energy += b * b;
                }
                double score = dot / Math.Sqrt(energy);
                if (score > best) { best = score; chosen = cand; }
            }
        }

        int at = (int)(chosen - inputStart) * channels;
        int half = hop * channels;
        for (int i = 0; i < hop; i++)
        {
            float w1 = hann[i], w2 = hann[i + hop];
            for (int c = 0; c < channels; c++)
            {
                int k = i * channels + c;
                ready[k] = tail[k] + input[at + k] * w1;
                tail[k] = input[at + half + k] * w2;
            }
        }
        if (previous < 0)   // nothing to overlap with yet: no fade-in at the very start
            for (int k = 0; k < half; k++) ready[k] = input[at + k];
        readyPos = 0; readyCount = half;

        previous = chosen;
        analysis += hop * speed;
        Trim(Math.Min(previous + hop, (long)Math.Round(analysis) - search));
        return true;
    }
}
