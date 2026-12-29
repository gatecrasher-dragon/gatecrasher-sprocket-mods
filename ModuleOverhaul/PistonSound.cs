using System;
using System.IO;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Piston engine sound by engine type (user, 2026-12-28): nothing to choose, the set follows what the player
    /// built. The vanilla sound is the gasoline four-stroke and stays untouched; turbines have their own (TurbineSound).
    /// Flat engines have a full set of four. Diesel, two-stroke and two-stroke
    /// diesel engines get their own five loops (idle, low, mid, high, unstable), made from the vanilla loops so they
    /// sit beside them, put into the vanilla audio controller in place of its clips; the controller's own pitch and
    /// blending stay as they are. Files: plugins\ModuleOverhaul\Assets\Sounds\[set]\[set]_[stage].wav.
    /// </summary>
    internal static class PistonSound
    {
        private static readonly string[] Running = { "low", "mid", "high", "unstable" };

        internal static void Register()
        {
            // Lookup falls back segment by segment, so each key covers every layout.
            EngineSound.Register("piston/diesel/four-stroke", () => Load("diesel"));
            EngineSound.Register("piston/diesel/two-stroke", () => Load("diesel_twostroke"));
            EngineSound.Register("piston/gasoline/two-stroke", () => Load("twostroke"));
            EngineSound.Register("piston/high-octane/two-stroke", () => Load("twostroke"));
            // Flat engines have the full set, their own gasoline loops included.
            EngineSound.Register("piston/gasoline/four-stroke/flat", () => Load("flat"));
            EngineSound.Register("piston/gasoline/two-stroke/flat", () => Load("flat_twostroke"));
            EngineSound.Register("piston/diesel/four-stroke/flat", () => Load("flat_diesel"));
            EngineSound.Register("piston/diesel/two-stroke/flat", () => Load("flat_diesel_twostroke"));
        }

        internal static EngineSoundSet Load(string set)
        {
            string dir = Path.Combine(ModFiles.Root, "Sounds", set);
            if (!Directory.Exists(dir)) { Plugin.Logger.LogWarning($"Engine sound: no folder for '{set}' ({dir}); vanilla sound kept."); return null; }
            AudioClip Clip(string stage)
            {
                string path = Path.Combine(dir, $"{set}_{stage}.wav");
                var (data, channels, rate) = ReadWav(path);
                return TurbineSound.MakeClip($"{set}_{stage}", data, channels, rate);
            }
            var s = new EngineSoundSet { KeepPitch = true, Idle = Clip("idle"), Running = new AudioClip[Running.Length] };
            for (int i = 0; i < Running.Length; i++) s.Running[i] = Clip(Running[i]);
            Plugin.Logger.LogInfo($"Engine sound: loaded the '{set}' loops.");
            return s;
        }

        /// <summary>16-bit PCM WAV -> interleaved floats.</summary>
        private static (float[] data, int channels, int rate) ReadWav(string path)
        {
            var b = File.ReadAllBytes(path);
            if (b.Length < 12 || b[0] != 'R' || b[8] != 'W') throw new InvalidDataException("not a WAV file");
            int pos = 12, channels = 0, rate = 0, bits = 0;
            while (pos + 8 <= b.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(b, pos, 4);
                int len = BitConverter.ToInt32(b, pos + 4);
                int body = pos + 8;
                if (id == "fmt ")
                {
                    channels = BitConverter.ToInt16(b, body + 2);
                    rate = BitConverter.ToInt32(b, body + 4);
                    bits = BitConverter.ToInt16(b, body + 14);
                }
                else if (id == "data")
                {
                    if (bits != 16 || channels <= 0) throw new InvalidDataException("only 16-bit PCM is supported");
                    int n = Math.Min(len, b.Length - body) / 2;
                    var d = new float[n];
                    for (int i = 0; i < n; i++) d[i] = BitConverter.ToInt16(b, body + i * 2) / 32768f;
                    return (d, channels, rate);
                }
                pos = body + len + (len & 1);
            }
            throw new InvalidDataException("no data chunk");
        }
    }
}
