using static Blackheads.Session.Role;

namespace Blackheads.Session
{
    // One-based row numbers in the shared compatibility matrix, independent of Input.ToolKind.
    public enum ToolCode : byte
    {
        Loop = 1, Tissue = 2, Spatula = 3, Vacuum = 4,
        Tweezers = 5, Strip = 6, Fingers = 7, VidalNeedle = 8
    }

    public enum Role : byte { None, Direct, Conditional, Access, Collect, Surface }
    public enum Owner : byte { Target, InFlight, Landed, Jaws, Tissue, Tray, Reservoir, Strip }

    // One contact with one part. Kind is the matrix column (01–12), never the instance ID.
    public struct EligibilityState
    {
        public ToolCode Tool;
        public byte Kind;
        public Owner Owner;
        public bool Active;          // Interactive variant, including after its last link is lost.
        public bool Linked;
        public bool Supported;
        public bool Occupied;        // Another grip prevents this action.
        public bool Landed;          // Registered contact with the skin (L).
        public double Path;          // Normalized exit travel, not the visible fraction.
        public bool CanRelease;
        public bool CanScrapeFromRest;
        public bool CenterCrossed;
        public bool EdgeReachable;
        public bool SideVisible;
        public bool AccessB;
        public bool Continuation;    // A complete route after needle access has been verified.
    }

    public static class SkinRules
    {
        // docs/technical/tools/compatibility.md, in ToolCode order.
        static readonly Role[,] Matrix =
        {
            // 01           02           03           04           05       06           07       08       09       10       11       12
            { Direct,      Conditional, Surface,     Conditional, Surface, Surface,     Surface, Surface, Direct,  Surface, Surface, Surface }, // Loop
            { Collect,     Collect,     Collect,     Collect,     Collect, Collect,     Collect, Collect, Collect, Collect, Surface, Surface }, // Tissue
            { Conditional, Surface,     Surface,     Surface,     Surface, Surface,     Surface, Surface, Direct,  Direct,  Surface, Surface }, // Spatula
            { Direct,      Surface,     Surface,     Surface,     Surface, Surface,     Surface, Surface, Direct,  Surface, Surface, Surface }, // Vacuum
            { Conditional, Conditional, Conditional, None,        None,    Conditional, Direct,  Direct,  None,    Direct,  None,    None    }, // Tweezers
            { Direct,      Surface,     Surface,     Surface,     Surface, Surface,     Surface, Direct,  Surface, Direct,  Surface, Surface }, // Strip
            { Direct,      Conditional, Conditional, Surface,     Direct,  Direct,      Surface, Surface, Direct,  Surface, Surface, Surface }, // Fingers
            { None,        Access,      Access,      None,        None,    None,        None,    None,    None,    None,    None,    None    }  // VidalNeedle
        };

        public static Role Get(ToolCode tool, byte kind)
        {
            if (tool < ToolCode.Loop || tool > ToolCode.VidalNeedle || kind < 1 || kind > 12)
                return None;
            return Matrix[(int)tool - 1, kind - 1];
        }

        // An allowed Surface action is reversible and needs no target or part ID.
        public static bool Allows(Role role, in EligibilityState state)
        {
            if (!state.Supported || role == None || role != Get(state.Tool, state.Kind))
                return false;
            if (role == Surface)
                return true;
            if (!state.Active || state.Occupied)
                return false;
            if (role == Collect)
                return state.Owner == Owner.Landed && state.Landed && !state.Linked;
            if (state.Owner != Owner.Target || !state.Linked || state.Landed)
                return false;
            // A rounded 1 may still be linked at cancellation. Reject non-finite travel.
            if (!(state.Path >= 0 && state.Path <= 1))
                return false;

            switch (role)
            {
                case Direct:
                    return true;
                case Access:
                    return !state.AccessB && state.Path == 0 && state.Continuation;
                case Conditional:
                    return MeetsCondition(state);
                default:
                    return false;
            }
        }

        static bool MeetsCondition(in EligibilityState state)
        {
            switch (state.Tool)
            {
                case ToolCode.Loop:
                    return state.Kind == 4 ? state.CanRelease : state.AccessB;
                case ToolCode.Fingers:
                    return state.AccessB;
                case ToolCode.Spatula:
                    return (state.CanScrapeFromRest && state.CenterCrossed) ||
                           (state.Path > 0 && state.EdgeReachable);
                case ToolCode.Tweezers:
                    bool needsAccess = state.Kind == 2 || state.Kind == 3;
                    return state.Path > 0 && state.SideVisible && (!needsAccess || state.AccessB);
                default:
                    return false;
            }
        }
    }
}
