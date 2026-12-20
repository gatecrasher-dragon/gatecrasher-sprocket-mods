using System;
using UnityEngine;

namespace ModuleOverhaul
{
    /// <summary>
    /// Per-frame tick for the engine sound watchdog, independent of any tank: leaving a battle for the designer stops
    /// every engine controller, so a sweep driven only by their updates never ran and a loop kept playing (user,
    /// 2026-12-20). Added once through BasePlugin.AddComponent, which registers it with IL2CPP.
    /// </summary>
    public class EngineSoundWatch : MonoBehaviour
    {
        public EngineSoundWatch(IntPtr ptr) : base(ptr) { }

        private void Update()
        {
            try { EngineSoundPlayer.Sweep(); } catch { }
        }
    }
}
