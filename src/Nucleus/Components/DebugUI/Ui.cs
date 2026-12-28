using System.Collections.Generic;
using BepInEx;
using UnityEngine;

namespace Nucleus.Components.DebugUI
{
    /// <summary>
    /// The debug window's drawing calls. Laying out the window and putting its texts together costs milliseconds, and IMGUI asks for it at
    /// least twice per frame, so the window's code runs <see cref="RefreshHz"/> times a second and while the mouse is used. What it draws
    /// is recorded, and the frames in between draw the record. Same signatures as <c>GUILayout</c>.
    /// </summary>
    internal static class Ui
    {
        private const float RefreshHz = 4f;
        private const float InputHoldSeconds = 0.25f;

        private enum OpKind : byte
        {
            Style,
            Texture,
            Slider,
            ScrollBegin,
            ScrollEnd,
        }

        private struct Op
        {
            public OpKind Kind;
            public Rect Rect;
            public string Text;
            public GUIStyle Style;
            public bool Hover;
            public bool On;
            public bool Enabled;
            public Color Color;
            public Color Background;
            public Color Content;
            public Vector2 Scroll;
            public float Value;
            public float Min;
            public float Max;
        }

        private static readonly List<Op> Ops = new List<Op>(512);
        private static readonly List<int> Groups = new List<int>(16);
        private static readonly GUIContent Temp = new GUIContent();
        private static int _frame = -1;
        private static bool _live;
        private static bool _recorded;
        private static bool _recording;
        private static float _next;
        private static float _liveUntil;
        private static int _scroll = -1;
        private static float _scrollEnd;

        /// <summary>
        /// The window's code runs in this frame. Asked inside the window; one answer for all events of a frame, since a layout pass and its
        /// repaint belong together. A mouse button counts only over the window or while it holds a control: in flight it fires the guns.
        /// </summary>
        public static bool Live(Vector2 size)
        {
            if (_frame != Time.frameCount)
            {
                _frame = Time.frameCount;
                float now = Time.realtimeSinceStartup;
                IInputSystem input = UnityInput.Current;
                bool over = Cursor.lockState != CursorLockMode.Locked && new Rect(Vector2.zero, size).Contains(Event.current.mousePosition);
                if (GUIUtility.hotControl != 0
                    || (over && (input.GetMouseButton(0) || input.GetMouseButtonUp(0) || input.mouseScrollDelta.y != 0f)))
                {
                    _liveUntil = now + InputHoldSeconds;
                }
                _live = !_recorded || now < _liveUntil || now >= _next;
                if (_live)
                {
                    _next = now + 1f / RefreshHz;
                }
            }
            return _live;
        }

        private static bool Repaint => Event.current.type == EventType.Repaint;

        /// <summary>The window shows something else now: its code runs in the next frame.</summary>
        public static void Refresh() => _next = 0f;

        /// <summary>Forgets the record (window closed, unloaded).</summary>
        public static void Clear()
        {
            Ops.Clear();
            Groups.Clear();
            _recorded = false;
            _recording = false;
        }

        public static void Begin()
        {
            _recording = Repaint;
            Groups.Clear();
            _scroll = -1;
            if (_recording)
            {
                Ops.Clear();
                _recorded = false;
            }
        }

        public static void End()
        {
            _recorded |= _recording;
            _recording = false;
        }

        /// <summary>Draws the record; only for a repaint.</summary>
        public static void Replay()
        {
            Color color = GUI.color;
            Color background = GUI.backgroundColor;
            Color content = GUI.contentColor;
            bool enabled = GUI.enabled;
            for (int i = 0; i < Ops.Count; i++)
            {
                Op op = Ops[i];
                GUI.color = op.Color;
                GUI.backgroundColor = op.Background;
                GUI.contentColor = op.Content;
                GUI.enabled = op.Enabled;
                switch (op.Kind)
                {
                    case OpKind.Style:
                        if (op.Style != null)
                        {
                            Temp.text = op.Text ?? "";
                            bool hover = op.Hover && op.Enabled && op.Rect.Contains(Event.current.mousePosition);
                            op.Style.Draw(op.Rect, Temp, hover, false, op.On, false);
                        }
                        break;
                    case OpKind.Texture:
                        GUI.DrawTexture(op.Rect, DebugTheme.WhiteTex);
                        break;
                    case OpKind.Slider:
                        GUI.HorizontalSlider(op.Rect, op.Value, op.Min, op.Max);
                        break;
                    case OpKind.ScrollBegin:
                        float bar = GUI.skin.verticalScrollbar.fixedWidth + GUI.skin.verticalScrollbar.margin.left;
                        GUI.BeginScrollView(op.Rect, op.Scroll, new Rect(0f, 0f, Mathf.Max(1f, op.Rect.width - bar), op.Max));
                        break;
                    case OpKind.ScrollEnd:
                        GUI.EndScrollView(false);
                        break;
                }
            }
            GUI.color = color;
            GUI.backgroundColor = background;
            GUI.contentColor = content;
            GUI.enabled = enabled;
        }

        public static void Label(string text, params GUILayoutOption[] options) => Label(text, GUI.skin.label, options);

        public static void Label(string text, GUIStyle style, params GUILayoutOption[] options)
        {
            Rect r = Place(text, style, options);
            if (Repaint && Visible(r))
            {
                GUI.Label(r, text, style);
                Record(OpKind.Style, r, text, style);
            }
        }

        public static void Box(string text, GUIStyle style, params GUILayoutOption[] options)
        {
            Rect r = Place(text, style, options);
            GUI.Box(r, text, style);
            if (Repaint && Visible(r))
            {
                Record(OpKind.Style, r, text, style);
            }
        }

        public static bool Button(string text, GUIStyle style, params GUILayoutOption[] options)
        {
            Rect r = Place(text, style, options);
            if (Repaint && Visible(r))
            {
                Record(OpKind.Style, r, text, style, hover: true);
            }
            return GUI.Button(r, text, style);
        }

        public static bool Toggle(bool value, string text, params GUILayoutOption[] options)
        {
            GUIStyle style = GUI.skin.toggle;
            Rect r = Place(text, style, options);
            if (Repaint && Visible(r))
            {
                Record(OpKind.Style, r, text, style, hover: true, on: value);
            }
            return GUI.Toggle(r, value, text, style);
        }

        public static float HorizontalSlider(float value, float min, float max, params GUILayoutOption[] options)
        {
            float result = GUILayout.HorizontalSlider(value, min, max, options);
            if (_recording)
            {
                Op op = Make(OpKind.Slider, GUILayoutUtility.GetLastRect());
                op.Value = value;
                op.Min = min;
                op.Max = max;
                Add(op);
            }
            return result;
        }

        /// <summary>A filled rectangle.</summary>
        public static void Fill(Rect r, Color color)
        {
            if (!Repaint || !Visible(r))
            {
                return;
            }
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(r, DebugTheme.WhiteTex);
            Record(OpKind.Texture, r, null, null);
            GUI.color = previous;
        }

        public static void BeginHorizontal(params GUILayoutOption[] options)
        {
            GUILayout.BeginHorizontal(options);
            Open(null);
        }

        public static void BeginHorizontal(GUIStyle style, params GUILayoutOption[] options)
        {
            GUILayout.BeginHorizontal(style, options);
            Open(style);
        }

        public static void EndHorizontal()
        {
            GUILayout.EndHorizontal();
            Close();
        }

        public static void BeginVertical(params GUILayoutOption[] options)
        {
            GUILayout.BeginVertical(options);
            Open(null);
        }

        public static void BeginVertical(GUIStyle style, params GUILayoutOption[] options)
        {
            GUILayout.BeginVertical(style, options);
            Open(style);
        }

        public static void EndVertical()
        {
            GUILayout.EndVertical();
            Close();
        }

        public static Vector2 BeginScrollView(Vector2 position)
        {
            position = GUILayout.BeginScrollView(position);
            if (_recording)
            {
                Op op = Make(OpKind.ScrollBegin, default);
                op.Scroll = position;
                _scroll = Ops.Count;
                _scrollEnd = 0f;
                Ops.Add(op);
            }
            return position;
        }

        public static void EndScrollView()
        {
            GUILayout.EndScrollView();
            if (_recording && _scroll >= 0)
            {
                Op op = Ops[_scroll];
                op.Rect = GUILayoutUtility.GetLastRect(); // known only once the view is closed
                op.Max = _scrollEnd;
                Ops[_scroll] = op;
                _scroll = -1;
                Add(Make(OpKind.ScrollEnd, default));
            }
        }

        private static Rect Place(string text, GUIStyle style, GUILayoutOption[] options)
        {
            Temp.text = text ?? "";
            Rect r = GUILayoutUtility.GetRect(Temp, style, options);
            if (_recording && _scroll >= 0)
            {
                _scrollEnd = Mathf.Max(_scrollEnd, r.yMax);
            }
            return r;
        }

        /// <summary>Not scrolled out of sight. The view's height is not known yet; the screen's is more than enough.</summary>
        private static bool Visible(Rect r)
        {
            if (!_recording || _scroll < 0)
            {
                return true;
            }
            float top = Ops[_scroll].Scroll.y;
            return r.yMax >= top && r.y <= top + Screen.height;
        }

        private static Op Make(OpKind kind, Rect r)
        {
            return new Op
            {
                Kind = kind,
                Rect = r,
                Enabled = GUI.enabled,
                Color = GUI.color,
                Background = GUI.backgroundColor,
                Content = GUI.contentColor,
            };
        }

        private static void Record(OpKind kind, Rect r, string text, GUIStyle style, bool hover = false, bool on = false)
        {
            if (!_recording)
            {
                return;
            }
            Op op = Make(kind, r);
            op.Text = text;
            op.Style = style;
            op.Hover = hover;
            op.On = on;
            Add(op);
        }

        private static void Add(Op op) => Ops.Add(op);

        /// <summary>A group is drawn before its contents, but its place is known only once it is closed.</summary>
        private static void Open(GUIStyle style)
        {
            if (!_recording)
            {
                return;
            }
            if (style == null)
            {
                Groups.Add(-1);
                return;
            }
            Groups.Add(Ops.Count);
            Record(OpKind.Style, default, null, style);
        }

        private static void Close()
        {
            if (!_recording || Groups.Count == 0)
            {
                return;
            }
            int index = Groups[Groups.Count - 1];
            Groups.RemoveAt(Groups.Count - 1);
            Rect r = GUILayoutUtility.GetLastRect();
            if (_scroll >= 0)
            {
                _scrollEnd = Mathf.Max(_scrollEnd, r.yMax);
            }
            if (index >= 0)
            {
                Op op = Ops[index];
                op.Rect = r;
                Ops[index] = op;
            }
        }
    }
}
