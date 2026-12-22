using UnityEngine;

namespace AIOverhaul
{
    /// <summary>Read by other mods through reflection (Battle Overhaul's map), so neither needs the other installed.</summary>
    public static class Api
    {
        /// <summary>Knocked out in AI Overhaul's terms: crew dead, or immobile with the commander dead. The tank the player
        /// controls counts only with its crew dead: the player can switch into a disabled tank and still fight from it. False
        /// when the tank is unknown.</summary>
        public static bool KnockedOut(GameObject vehicle)
        {
            if (vehicle == null) return false;
            var root = vehicle.transform.root.gameObject;
            foreach (var b in Brain.All.Values)
                if (b != null && b.Root != null && b.Root.Pointer == root.Pointer)
                    return b.KnockedOut && (root.Pointer != Player.Root || b.CrewFraction <= 0.01f);
            return false;
        }

        /// <summary>What an AI tank is doing right now in AI Overhaul's terms ("Hull-down", "Flanking", ...), or null when
        /// it has no move or tactic of ours (the game's own plan then applies).</summary>
        public static string Doing(GameObject vehicle)
        {
            if (vehicle == null) return null;
            var root = vehicle.transform.root.gameObject;
            foreach (var b in Brain.All.Values)
            {
                if (b == null || b.Root == null || b.Root.Pointer != root.Pointer) continue;
                if (b.Retreating || b.RetreatingNow) return "Falling back";
                string move = b.Move switch
                {
                    MoveKind.HullDown => "Hull-down",
                    MoveKind.Peek => "Peeking from cover",
                    MoveKind.HoldAngle => "Angling armour",
                    MoveKind.Bound => "Bounding to cover",
                    MoveKind.FaceThreat => "Turning to the threat",
                    MoveKind.Ambush => "Waiting in ambush",
                    _ => null,
                };
                if (move != null) return move;
                return b.Tactic switch
                {
                    Tactic.Charge => "Charging",
                    Tactic.PincerHold => "Pinning the enemy",
                    Tactic.PincerFlank => "Flanking",
                    Tactic.Stalk => "Stalking",
                    Tactic.Scout => "Scouting",
                    Tactic.ScoutHold => "Watching",
                    Tactic.Finish => "Finishing a target",
                    _ => null,
                };
            }
            return null;
        }
    }
}
