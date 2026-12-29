using System;
using System.Globalization;
using Nucleus.Net;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using UnityEngine;

namespace Nucleus.Components.DebugUI
{
    /// <summary>
    /// Cached dark tactical IMGUI theme, solid 1x1 textures, color palette, and reusable widgets
    /// (cards, badges, progress bars, section headers). Zero per-frame Texture2D or GUIStyle allocations.
    /// </summary>
    internal static class DebugTheme
    {
        public static readonly Color BgWindow = new Color(0.08f, 0.10f, 0.13f, 0.94f);
        public static readonly Color BgCard = new Color(0.12f, 0.15f, 0.19f, 0.95f);
        public static readonly Color BgCardAlt = new Color(0.15f, 0.18f, 0.23f, 0.95f);
        public static readonly Color BgHeader = new Color(0.16f, 0.20f, 0.26f, 0.98f);
        public static readonly Color BgBarTrack = new Color(0.06f, 0.08f, 0.10f, 0.95f);
        public static readonly Color BgTab = new Color(0.14f, 0.17f, 0.22f, 0.95f);
        public static readonly Color BgTabActive = new Color(0.22f, 0.36f, 0.52f, 1.0f);
        public static readonly Color BgButton = new Color(0.18f, 0.22f, 0.28f, 0.95f);
        public static readonly Color BgButtonHover = new Color(0.24f, 0.31f, 0.40f, 1.0f);

        public static readonly Color TextPrimary = new Color(0.92f, 0.95f, 0.98f, 1f);
        public static readonly Color TextMuted = new Color(0.62f, 0.69f, 0.77f, 1f);
        public static readonly Color TextAccent = new Color(0.45f, 0.78f, 1.00f, 1f);

        public static readonly Color Good = new Color(0.26f, 0.80f, 0.46f, 1f);
        public static readonly Color Warn = new Color(0.96f, 0.74f, 0.22f, 1f);
        public static readonly Color Bad = new Color(0.94f, 0.32f, 0.32f, 1f);
        public static readonly Color Neutral = new Color(0.68f, 0.74f, 0.80f, 1f);

        public static readonly Color RoleStrike = new Color(0.96f, 0.55f, 0.20f, 1f);
        public static readonly Color RoleSead = new Color(0.88f, 0.36f, 0.86f, 1f);
        public static readonly Color RoleSoj = new Color(0.66f, 0.48f, 0.96f, 1f);
        public static readonly Color RoleEscort = new Color(0.26f, 0.82f, 0.88f, 1f);
        public static readonly Color RoleCap = new Color(0.32f, 0.74f, 0.96f, 1f);
        public static readonly Color RoleIntercept = new Color(0.96f, 0.32f, 0.36f, 1f);
        public static readonly Color RoleAwacs = new Color(0.38f, 0.62f, 1.00f, 1f);

        private static bool _ready;
        private static Texture2D _texWindow;
        private static Texture2D _texCard;
        private static Texture2D _texCardAlt;
        private static Texture2D _texHeader;
        private static Texture2D _texTab;
        private static Texture2D _texTabActive;
        private static Texture2D _texButton;
        private static Texture2D _texButtonHover;
        private static Texture2D _texWhite;

        public static GUIStyle Window;
        public static GUIStyle Card;
        public static GUIStyle CardAlt;
        public static GUIStyle HeaderBox;
        public static GUIStyle Title;
        public static GUIStyle Section;
        public static GUIStyle Label;
        public static GUIStyle LabelBold;
        public static GUIStyle LabelMuted;
        public static GUIStyle LabelSmall;
        public static GUIStyle Badge;
        public static GUIStyle Tab;
        public static GUIStyle TabActive;
        public static GUIStyle Button;
        public static GUIStyle ChipButton;
        public static GUIStyle MarkerLabel;

        public static void Ensure()
        {
            if (_ready && _texWhite != null)
            {
                return;
            }
            Dispose();
            _texWindow = Solid(BgWindow);
            _texCard = Solid(BgCard);
            _texCardAlt = Solid(BgCardAlt);
            _texHeader = Solid(BgHeader);
            _texTab = Solid(BgTab);
            _texTabActive = Solid(BgTabActive);
            _texButton = Solid(BgButton);
            _texButtonHover = Solid(BgButtonHover);
            _texWhite = Solid(Color.white);

            Window = new GUIStyle(GUI.skin.window)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                padding = new RectOffset(8, 8, 24, 8),
            };
            Window.normal.background = _texWindow;
            Window.onNormal.background = _texWindow;
            Window.normal.textColor = TextPrimary;
            Window.onNormal.textColor = TextPrimary;

            Card = new GUIStyle(GUI.skin.box)
            {
                padding = new RectOffset(8, 8, 6, 6),
                margin = new RectOffset(0, 0, 3, 3),
            };
            Card.normal.background = _texCard;

            CardAlt = new GUIStyle(Card);
            CardAlt.normal.background = _texCardAlt;

            HeaderBox = new GUIStyle(GUI.skin.box)
            {
                padding = new RectOffset(6, 6, 4, 4),
                margin = new RectOffset(0, 0, 0, 4),
            };
            HeaderBox.normal.background = _texHeader;

            Title = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                richText = true,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 2),
            };
            Title.normal.textColor = TextPrimary;

            Section = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                richText = true,
                padding = new RectOffset(0, 0, 2, 2),
                margin = new RectOffset(0, 0, 4, 2),
            };
            Section.normal.textColor = TextAccent;

            Label = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                richText = true,
                wordWrap = true,
                padding = new RectOffset(0, 0, 1, 1),
                margin = new RectOffset(0, 0, 0, 0),
            };
            Label.normal.textColor = TextPrimary;

            LabelBold = new GUIStyle(Label) { fontStyle = FontStyle.Bold };

            LabelMuted = new GUIStyle(Label);
            LabelMuted.normal.textColor = TextMuted;

            LabelSmall = new GUIStyle(Label) { fontSize = 10 };
            LabelSmall.normal.textColor = TextMuted;

            Badge = new GUIStyle(GUI.skin.box)
            {
                fontSize = 10,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(5, 5, 1, 1),
                margin = new RectOffset(0, 4, 1, 1),
            };
            Badge.normal.background = _texWhite;
            Badge.normal.textColor = new Color(0.05f, 0.07f, 0.09f, 1f);

            Tab = new GUIStyle(GUI.skin.button)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                padding = new RectOffset(10, 10, 4, 4),
                margin = new RectOffset(0, 3, 0, 0),
            };
            Tab.normal.background = _texTab;
            Tab.hover.background = _texButtonHover;
            Tab.active.background = _texTabActive;
            Tab.normal.textColor = TextMuted;
            Tab.hover.textColor = TextPrimary;
            Tab.active.textColor = TextPrimary;

            TabActive = new GUIStyle(Tab);
            TabActive.normal.background = _texTabActive;
            TabActive.hover.background = _texTabActive;
            TabActive.normal.textColor = TextPrimary;

            Button = new GUIStyle(GUI.skin.button)
            {
                fontSize = 11,
                padding = new RectOffset(8, 8, 3, 3),
                margin = new RectOffset(2, 2, 1, 1),
            };
            Button.normal.background = _texButton;
            Button.hover.background = _texButtonHover;
            Button.active.background = _texTabActive;
            Button.normal.textColor = TextPrimary;
            Button.hover.textColor = Color.white;

            ChipButton = new GUIStyle(Button)
            {
                fontSize = 10,
                fontStyle = FontStyle.Bold,
                padding = new RectOffset(6, 6, 2, 2),
                margin = new RectOffset(0, 4, 2, 2),
            };

            MarkerLabel = new GUIStyle(GUI.skin.box)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(5, 5, 2, 2),
                richText = true,
            };
            MarkerLabel.normal.background = _texWindow;
            MarkerLabel.normal.textColor = TextPrimary;

            _ready = true;
        }

        public static void Dispose()
        {
            DestroyTex(ref _texWindow);
            DestroyTex(ref _texCard);
            DestroyTex(ref _texCardAlt);
            DestroyTex(ref _texHeader);
            DestroyTex(ref _texTab);
            DestroyTex(ref _texTabActive);
            DestroyTex(ref _texButton);
            DestroyTex(ref _texButtonHover);
            DestroyTex(ref _texWhite);
            _ready = false;
            Ui.Clear();
        }

        private static void DestroyTex(ref Texture2D tex)
        {
            if (tex != null)
            {
                UnityEngine.Object.Destroy(tex);
                tex = null;
            }
        }

        private static Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        public static Texture2D WhiteTex => _texWhite;

        public static void DrawClientStatusCard(string waitingWhat)
        {
            Ui.BeginVertical(Card);
            if (!ClientDebugState.ConnectedToNucleus)
            {
                Ui.Label(Colored("Connected to Vanilla Server", Warn), Title);
                Ui.Label("No Nucleus handshake received from this server. Remote AI " + waitingWhat
                    + " is unavailable; local client trace, PlayerTracker, and Terrain DEM remain active.", LabelMuted);
            }
            else if (!ClientDebugState.Allowed)
            {
                Ui.Label(Colored("Remote Debug Locked by Server", Warn), Title);
                Ui.Label("The host's [Net] ClientDebug setting currently restricts remote " + waitingWhat
                    + " (Off or Spectators only). Local client trace & DEM remain active.", LabelMuted);
            }
            else
            {
                Ui.Label(Colored("Syncing " + waitingWhat + " from Nucleus Server (v" + ClientDebugState.ServerVersion + ")...", Neutral), Title);
                Ui.Label("Waiting for live snapshot from host...", LabelMuted);
            }
            Ui.EndVertical();
        }

        public static Color ColorOf(DecisionTone tone)
        {
            switch (tone)
            {
                case DecisionTone.Good: return Good;
                case DecisionTone.Warn: return Warn;
                case DecisionTone.Bad: return Bad;
                default: return Neutral;
            }
        }

        public static Color ColorOf(MissionType role)
        {
            switch (role)
            {
                case MissionType.Strike: return RoleStrike;
                case MissionType.Sead: return RoleSead;
                case MissionType.Soj: return RoleSoj;
                case MissionType.Escort: return RoleEscort;
                case MissionType.Cap: return RoleCap;
                case MissionType.Intercept: return RoleIntercept;
                case MissionType.Awacs: return RoleAwacs;
                default: return Neutral;
            }
        }

        public static Color ColorOf(RequestState state)
        {
            switch (state)
            {
                case RequestState.Flying: return Good;
                case RequestState.Waiting: return Warn;
                case RequestState.Rejected: return Bad;
                case RequestState.Done: return TextMuted;
                default: return TextAccent;
            }
        }

        public static Color ColorOf(BrainMode mode)
        {
            switch (mode)
            {
                case BrainMode.MissileDefeat:
                case BrainMode.GunsDefence:
                case BrainMode.Threat:
                    return Bad;
                case BrainMode.Wvr:
                case BrainMode.Guns:
                case BrainMode.Merge:
                    return RoleStrike;
                case BrainMode.Bvr:
                case BrainMode.MissileEngage:
                    return RoleCap;
                case BrainMode.Separate:
                    return Warn;
                default:
                    return Neutral;
            }
        }

        public static string Hex(Color c)
        {
            Color32 c32 = c;
            return "#" + c32.r.ToString("X2") + c32.g.ToString("X2") + c32.b.ToString("X2");
        }

        public static string Colored(string text, Color c) => "<color=" + Hex(c) + ">" + text + "</color>";

        public static void DrawBadge(string text, Color bg, float minWidth = 0f)
        {
            Color prevBg = GUI.backgroundColor;
            GUI.backgroundColor = bg;
            if (minWidth > 0f)
            {
                Ui.Box(text, Badge, GUILayout.MinWidth(minWidth), GUILayout.ExpandWidth(false));
            }
            else
            {
                Ui.Box(text, Badge, GUILayout.ExpandWidth(false));
            }
            GUI.backgroundColor = prevBg;
        }

        public static bool DrawChip(string text, Color accent)
        {
            Color prev = GUI.contentColor;
            GUI.contentColor = accent;
            bool clicked = Ui.Button(text, ChipButton, GUILayout.ExpandWidth(false));
            GUI.contentColor = prev;
            return clicked;
        }

        public static void DrawBar(string label, float fraction, Color fillColor, string rightText, float labelWidth = 68f)
        {
            Ui.BeginHorizontal();
            if (!string.IsNullOrEmpty(label))
            {
                Ui.Label(label, LabelMuted, GUILayout.Width(labelWidth));
            }
            Rect r = GUILayoutUtility.GetRect(80f, 14f, GUILayout.ExpandWidth(true));
            Ui.Fill(r, BgBarTrack);
            float f = Mathf.Clamp01(fraction);
            if (f > 0.001f)
            {
                Ui.Fill(new Rect(r.x + 1f, r.y + 1f, Math.Max(2f, (r.width - 2f) * f), r.height - 2f), fillColor);
            }
            if (!string.IsNullOrEmpty(rightText))
            {
                Ui.Label(rightText, LabelSmall, GUILayout.Width(72f));
            }
            Ui.EndHorizontal();
        }

        public static string F(float value, string format) => value.ToString(format, CultureInfo.InvariantCulture);
    }
}
