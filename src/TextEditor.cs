using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Shade
{
    /// <summary>
    /// Minimal text editing model for the custom-drawn UI: caret, select-all,
    /// clipboard, word delete, and (multi-line) wrapping with up/down movement.
    /// </summary>
    sealed class TextEditor
    {
        public enum R { None, Handled, Commit, Cancel, Tab }

        public string Text;
        public int Caret;
        public bool SelAll;
        public readonly bool Multi;
        readonly int _max;

        // wrap cache (multi-line)
        public readonly List<int> LS = new List<int>(), LL = new List<int>();
        string _wText; float _wWidth; Font _wFont;

        public TextEditor(string text, bool multi = false, int max = 200)
        {
            Text = text ?? ""; Caret = Text.Length; Multi = multi; _max = max;
        }

        public void Layout(Font f, float width)
        {
            if (ReferenceEquals(_wText, Text) && _wWidth == width && _wFont == f) return;
            Gfx.Wrap(Text, f, width, LS, LL);
            _wText = Text; _wWidth = width; _wFont = f;
        }

        public int LineOf(int pos)
        {
            int li = 0;
            for (int i = 0; i < LS.Count; i++) if (LS[i] <= pos) li = i; else break;
            return li;
        }

        /// <summary>Index in line li closest to x (logical px).</summary>
        public int IndexAt(int li, float x, Font f)
        {
            li = Math.Max(0, Math.Min(LS.Count - 1, li));
            int s = LS[li], n = LL[li], best = s;
            float prev = 0;
            for (int k = 1; k <= n; k++)
            {
                float w = Gfx.MeasureW(Text.Substring(s, k), f);
                if (x < (prev + w) / 2) return s + k - 1;
                prev = w; best = s + k;
            }
            // don't land after a wrapped line's trailing space (that's the next line's start)
            if (li < LS.Count - 1 && best == LS[li + 1] && n > 0 && Text[best - 1] == ' ') best--;
            return best;
        }

        public void Insert(string s)
        {
            if (Multi) s = s.Replace("\r\n", "\n").Replace('\r', '\n');
            else s = s.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
            s = s.Replace('\t', ' ');
            if (SelAll) { Text = ""; Caret = 0; SelAll = false; }
            if (Text.Length + s.Length > _max) s = s.Substring(0, Math.Max(0, _max - Text.Length));
            if (s.Length == 0) return;
            Text = Text.Insert(Caret, s);
            Caret += s.Length;
        }

        public R Key(int vk, bool ctrl, bool shift, Font f)
        {
            switch (vk)
            {
                case 0x0D:
                    if (Multi && !ctrl) { Insert("\n"); return R.Handled; }
                    return R.Commit;
                case 0x1B: return R.Cancel;
                case 0x09: return R.Tab;
                case 0x25: if (SelAll) { SelAll = false; Caret = 0; } else Caret = ctrl ? WordLeft() : Math.Max(0, Caret - 1); break;
                case 0x27: if (SelAll) { SelAll = false; Caret = Text.Length; } else Caret = ctrl ? WordRight() : Math.Min(Text.Length, Caret + 1); break;
                case 0x24:
                    SelAll = false;
                    Caret = (Multi && !ctrl && LS.Count > 0) ? LS[LineOf(Caret)] : 0;
                    break;
                case 0x23:
                    SelAll = false;
                    if (Multi && !ctrl && LS.Count > 0) { int li = LineOf(Caret); Caret = IndexAt(li, float.MaxValue, f); }
                    else Caret = Text.Length;
                    break;
                case 0x26: case 0x28:
                    if (!Multi) return R.None;
                    SelAll = false;
                    if (LS.Count > 0)
                    {
                        int li = LineOf(Caret);
                        int target = li + (vk == 0x26 ? -1 : 1);
                        if (target < 0) Caret = 0;
                        else if (target >= LS.Count) Caret = Text.Length;
                        else Caret = IndexAt(target, Gfx.MeasureW(Text.Substring(LS[li], Caret - LS[li]), f), f);
                    }
                    break;
                case 0x08:
                    if (SelAll) Clear();
                    else if (Caret > 0)
                    {
                        int k = ctrl ? WordLeft() : Caret - 1;
                        Text = Text.Remove(k, Caret - k); Caret = k;
                    }
                    break;
                case 0x2E:
                    if (SelAll) Clear();
                    else if (Caret < Text.Length)
                    {
                        int k = ctrl ? WordRight() : Caret + 1;
                        Text = Text.Remove(Caret, k - Caret);
                    }
                    break;
                case 0x41 when ctrl: SelAll = Text.Length > 0; break;
                case 0x43 when ctrl: Clip.Text(Text); break;
                case 0x58 when ctrl: if (SelAll) { Clip.Text(Text); Clear(); } break;
                case 0x56 when ctrl:
                    try { if (Clipboard.ContainsText()) Insert(Clipboard.GetText()); } catch { }
                    break;
                default: return R.None;
            }
            return R.Handled;
        }

        void Clear() { Text = ""; Caret = 0; SelAll = false; }

        int WordLeft()
        {
            int k = Caret;
            while (k > 0 && char.IsWhiteSpace(Text[k - 1])) k--;
            while (k > 0 && !char.IsWhiteSpace(Text[k - 1])) k--;
            return k;
        }

        int WordRight()
        {
            int k = Caret, n = Text.Length;
            while (k < n && !char.IsWhiteSpace(Text[k])) k++;
            while (k < n && char.IsWhiteSpace(Text[k])) k++;
            return k;
        }
    }
}
