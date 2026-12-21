using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace FamiStudio
{
    // F4A (Famicom 4-bit ADPCM, YM2608 ADPCM-B based) sample data and NSFP container support.
    //
    // This is a port of tools/pvitool/pvilib.h and nsfplay/contrib/nsfp.h from the nsfplay_F4A project. The ADPCM encoder
    // must stay bit-exact with the C++ one (same arithmetic as the F4A decoder).
    public class F4ALayout
    {
        public struct Entry
        {
            public ushort Start; // In 32-byte units from the start of the PVI data part.
            public ushort End;   // Inclusive.
            public int    DeltaN; // Delta-N that plays the sample at its encoded rate.
        }

        public List<DPCMSample> Samples = new List<DPCMSample>();
        public Dictionary<int, Entry> Entries = new Dictionary<int, Entry>(); // Keyed by sample ID, the project is cloned between layout creation and song export.
        public byte[] Data = new byte[0]; // PVI data part, ADPCM-B nibbles.

        public bool IsEmpty => Samples.Count == 0;
    }

    public static class F4AExport
    {
        // 8 MHz / 144, the F4A sample tick.
        public const double OpnaRate = 8000000.0 / 144.0;

        // Real hardware limit of the PVI data part (the last 256 bytes of the 2MB window are reserved).
        public const int MaxDataSize = 0x1FFF00;

        // Samples are encoded at the rate of the WAV source, but never above this (limits the data size).
        public const int MaxEncodeRate = 22050;

        public const int MaxPviEntries = 128;

        //------------------------------------------------------------------------------------------------------------
        // ADPCM-B
        //------------------------------------------------------------------------------------------------------------

        private static readonly int[] StepScale = { 57, 57, 57, 57, 77, 102, 128, 153 };

        private struct Decoder
        {
            public int Accum;
            public int Step;

            public int Feed(int d)
            {
                var delta = (2 * (d & 7) + 1) * Step / 8;
                if ((d & 8) != 0) delta = -delta;
                Accum = Math.Min(32767, Math.Max(-32768, Accum + delta));
                Step  = Math.Min(24576, Math.Max(127, Step * StepScale[d & 7] / 64));
                return Accum;
            }
        }

        public static int DeltaNForRate(double rate)
        {
            var v = Math.Floor(rate * 65536.0 / OpnaRate + 0.5);
            return (int)Math.Min(65535.0, Math.Max(1.0, v));
        }

        public static double RateOfDeltaN(int deltaN)
        {
            return deltaN * OpnaRate / 65536.0;
        }

        // Windowed sinc resampler, anti-aliased when going down.
        public static float[] Resample(float[] x, double src, double dst)
        {
            if (x.Length == 0) return x;
            if (Math.Abs(src - dst) < 1e-9) return x;

            var scale = Math.Min(1.0, dst / src);
            var half  = 16.0 / scale;
            var nout  = (int)Math.Floor((double)x.Length * dst / src);
            var y = new float[nout];

            for (int j = 0; j < nout; j++)
            {
                var t  = (double)j * src / dst;
                var i0 = (long)Math.Ceiling(t - half);
                var i1 = (long)Math.Floor(t + half);
                var acc = 0.0;

                for (long i = i0; i <= i1; i++)
                {
                    if (i < 0 || i >= x.Length) continue;
                    var d = (double)i - t;
                    var a = d * scale;
                    var sinc = Math.Abs(a) < 1e-12 ? 1.0 : Math.Sin(Math.PI * a) / (Math.PI * a);
                    var w = d / half;
                    var win = 0.42 + 0.5 * Math.Cos(Math.PI * w) + 0.08 * Math.Cos(2 * Math.PI * w);
                    acc += x[i] * scale * sinc * win;
                }

                y[j] = (float)acc;
            }

            return y;
        }

        // Encodes the target samples (-32768..32767) to ADPCM-B nibbles, closed loop. Padded with silence so that the
        // 3 nibbles the chip never plays are silent and the size is a whole number of 32-byte units.
        public static byte[] Encode(int[] target, out int units)
        {
            var n = target.Length + 3;
            units = Math.Max(1, (n + 63) / 64);
            var total = units * 64;
            var output = new byte[units * 32];
            var dec = new Decoder { Accum = 0, Step = 127 };
            byte cur = 0;

            for (int i = 0; i < total; i++)
            {
                var tg = i < target.Length ? target[i] : 0;
                var best = 0;
                var bestErr = 1 << 30;

                for (int c = 0; c < 16; c++)
                {
                    var t = dec;
                    var v = t.Feed(c);
                    var e = Math.Abs(v - tg);
                    if (e < bestErr)
                    {
                        bestErr = e;
                        best = c;
                    }
                }

                dec.Feed(best);

                if ((i & 1) != 0)
                    output[i >> 1] = (byte)(cur | best);
                else
                    cur = (byte)(best << 4);
            }

            return output;
        }

        // Converts a WAV source to ADPCM-B. Returns null if the sample has no usable WAV source.
        public static byte[] EncodeSample(DPCMSample sample, out int units, out int deltaN)
        {
            units  = 0;
            deltaN = 0;

            var wav = sample.SourceWavData;
            if (wav == null || wav.Samples == null || wav.Samples.Length == 0)
                return null;

            double srcRate = wav.SampleRate;
            deltaN = DeltaNForRate(Math.Min(srcRate, MaxEncodeRate));

            var x = new float[wav.Samples.Length];
            for (int i = 0; i < x.Length; i++)
                x[i] = wav.Samples[i] / 32768.0f;

            var y = Resample(x, srcRate, RateOfDeltaN(deltaN));
            var target = new int[y.Length];

            for (int i = 0; i < y.Length; i++)
            {
                var v = y[i] * 32767.0;
                if (v > 32767)  v = 32767;
                if (v < -32768) v = -32768;
                target[i] = (int)Math.Round(v, MidpointRounding.ToEven);
            }

            return Encode(target, out units);
        }

        //------------------------------------------------------------------------------------------------------------
        // Layout
        //------------------------------------------------------------------------------------------------------------

        public static List<DPCMSample> GetUsedSamples(Project project)
        {
            var used = new HashSet<DPCMSample>();

            foreach (var inst in project.Instruments)
            {
                if (inst.IsF4A)
                {
                    foreach (var mapping in inst.F4AMappings.Values)
                    {
                        if (mapping.Sample != null)
                            used.Add(mapping.Sample);
                    }
                }
            }

            // Project order, so the layout is stable between exports.
            var list = new List<DPCMSample>();
            foreach (var s in project.Samples)
            {
                if (used.Contains(s))
                    list.Add(s);
            }

            return list;
        }

        // Builds the PVI data part for all samples used by the F4A instruments of the project. Returns null on error.
        public static F4ALayout BuildLayout(Project project)
        {
            var layout = new F4ALayout();
            var samples = GetUsedSamples(project);
            var data = new List<byte>();
            var unitCount = 0;

            if (samples.Count > MaxPviEntries)
            {
                Log.LogMessage(LogSeverity.Error, $"F4A supports at most {MaxPviEntries} samples, the project uses {samples.Count}.");
                return null;
            }

            foreach (var sample in samples)
            {
                var enc = EncodeSample(sample, out var units, out var deltaN);

                if (enc == null)
                {
                    Log.LogMessage(LogSeverity.Error, $"The F4A sample '{sample.Name}' has no WAV source data (DMC samples cannot be used by F4A).");
                    return null;
                }

                if (unitCount + units > 0xFFFE)
                {
                    Log.LogMessage(LogSeverity.Error, "The F4A samples are too large (more than 0xFFFE units of 32 bytes).");
                    return null;
                }

                layout.Samples.Add(sample);
                layout.Entries[sample.Id] = new F4ALayout.Entry { Start = (ushort)unitCount, End = (ushort)(unitCount + units - 1), DeltaN = deltaN };
                data.AddRange(enc);
                unitCount += units;
            }

            if (data.Count > MaxDataSize)
            {
                Log.LogMessage(LogSeverity.Error, $"The F4A sample data is {data.Count} bytes, the real hardware limit is {MaxDataSize} bytes (0x{MaxDataSize:X}). Remove samples or use shorter ones.");
                return null;
            }

            layout.Data = data.ToArray();
            return layout;
        }

        //------------------------------------------------------------------------------------------------------------
        // PVI file
        //------------------------------------------------------------------------------------------------------------

        // Builds a PVI2 file (header 0x210 bytes, table of start/end, data).
        public static byte[] BuildPvi(F4ALayout layout)
        {
            var count = layout.Samples.Count;
            var pvi = new byte[0x210 + layout.Data.Length];

            pvi[0] = (byte)'P'; pvi[1] = (byte)'V'; pvi[2] = (byte)'I'; pvi[3] = (byte)'2';
            pvi[4] = 0x10;
            pvi[6] = 0x10;
            pvi[7] = 0x02;
            var defaultDelta = count > 0 ? layout.Entries[layout.Samples[0].Id].DeltaN : 0;
            pvi[8]  = (byte)(defaultDelta & 255);
            pvi[9]  = (byte)(defaultDelta >> 8);
            pvi[10] = 2;
            pvi[11] = (byte)count;

            for (int i = 0; i < count; i++)
            {
                var e = layout.Entries[layout.Samples[i].Id];
                pvi[0x10 + 4 * i + 0] = (byte)(e.Start & 255);
                pvi[0x10 + 4 * i + 1] = (byte)(e.Start >> 8);
                pvi[0x10 + 4 * i + 2] = (byte)(e.End & 255);
                pvi[0x10 + 4 * i + 3] = (byte)(e.End >> 8);
            }

            Array.Copy(layout.Data, 0, pvi, 0x210, layout.Data.Length);
            return pvi;
        }

        //------------------------------------------------------------------------------------------------------------
        // NSFP container (doc/NSFP_FORMAT.md in nsfplay_F4A)
        //------------------------------------------------------------------------------------------------------------

        private const int NsfpBlock = 256;

        private static uint[] crcTable;

        public static uint Crc32(byte[] data)
        {
            if (crcTable == null)
            {
                crcTable = new uint[256];
                for (uint i = 0; i < 256; i++)
                {
                    var c = i;
                    for (int k = 0; k < 8; k++)
                        c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
                    crcTable[i] = c;
                }
            }

            var crc = 0xFFFFFFFFu;
            foreach (var b in data)
                crc = crcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            return crc ^ 0xFFFFFFFFu;
        }

        private static void WriteU16(List<byte> o, int v) { o.Add((byte)(v & 255)); o.Add((byte)((v >> 8) & 255)); }
        private static void WriteU32(List<byte> o, uint v) { WriteU16(o, (int)(v & 0xFFFF)); WriteU16(o, (int)(v >> 16)); }

        private static void PadToBlock(List<byte> o)
        {
            while ((o.Count % NsfpBlock) != 0)
                o.Add(0);
        }

        private static void AppendChunk(List<byte> o, string type, uint flags, byte[] payload)
        {
            foreach (var c in type)
                o.Add((byte)c);
            WriteU32(o, flags);
            WriteU32(o, (uint)payload.Length);
            WriteU32(o, Crc32(payload));
            PadToBlock(o);
            o.AddRange(payload);
            PadToBlock(o);
        }

        // Builds an NSFP file from an NSF and a PVI file. Both chunks are flagged as required.
        public static byte[] BuildNsfp(byte[] nsf, byte[] pvi)
        {
            var o = new List<byte>();
            o.Add((byte)'N'); o.Add((byte)'S'); o.Add((byte)'F'); o.Add((byte)'P');
            WriteU16(o, 1);
            WriteU16(o, 0);
            WriteU32(o, pvi != null ? 2u : 1u);
            WriteU32(o, 0);
            PadToBlock(o);
            AppendChunk(o, "NSF ", 1, nsf);
            if (pvi != null)
                AppendChunk(o, "F4A ", 1, pvi);
            return o.ToArray();
        }
    }

    // Identifies a unique entry of the F4A mapping list written in the song data.
    public struct F4AMappingKey : IEquatable<F4AMappingKey>
    {
        public DPCMSample Sample;
        public int  DeltaN;  // 0 = encoded rate.
        public int  Level;
        public bool Loop;

        public bool Equals(F4AMappingKey o) => Sample == o.Sample && DeltaN == o.DeltaN && Level == o.Level && Loop == o.Loop;
        public override bool Equals(object obj) => obj is F4AMappingKey k && Equals(k);
        public override int GetHashCode() => HashCode.Combine(Sample, DeltaN, Level, Loop);
    }
}
