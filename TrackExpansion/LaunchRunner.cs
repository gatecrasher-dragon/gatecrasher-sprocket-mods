using System;
using UnityEngine;

namespace TrackExpansion
{
    /// <summary>Builds the parts a few per frame from the part database's load, and draws the launch progress bar.</summary>
    public class LaunchRunner : MonoBehaviour
    {
        public LaunchRunner(IntPtr ptr) : base(ptr) { }

        private void Update()
        {
            try { Injection.BuildSome(LaunchProgress.Busy ? 100 : 25); }   // behind the loading screen longer frames do not show
            catch (Exception e) { Plugin.Logger.LogError($"Launch build stopped: {e}"); }
        }

        private void OnGUI()
        {
            LaunchProgress.Draw("TrackExpansion", s => Plugin.Logger.LogInfo(s));
        }
    }
}
