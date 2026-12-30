using System;
using UnityEngine;
using UnityEngine.UI;
using static Radian.UiKit;

namespace Radian
{
    /// <summary>
    /// Three arcade-style initials, entered by tapping letters, typing, or steering a highlight with arrows or a
    /// gamepad. The third letter saves by itself after a moment, which leaves time to correct it.
    /// </summary>
    public sealed class InitialsPad
    {
        public const char Erase = '<';
        public const int Length = 3, Columns = 9;
        const string Keys = "ABCDEFGHIJKLMNOPQRSTUVWXYZ<";
        const float Grace = 0.9f;

        public readonly GameObject Root;
        public string Text { get; private set; } = "";
        readonly Action<string> done;
        readonly Text[] slots = new Text[Length];
        readonly Image[] slotBacks = new Image[Length], keys = new Image[Keys.Length];
        int cursor = -1;
        float saveIn;

        public InitialsPad(Transform parent, Vector2 pos, Action click, Action<string> done)
        {
            this.done = done;
            var root = Node("Initials", parent, Top, pos, new Vector2(940, 436));
            Root = root.gameObject;
            Label("TAP YOUR INITIALS", root, TopLeft, new Vector2(6, 0), new Vector2(560, 100), 48, Color.white, TextAnchor.MiddleLeft, true);
            for (int i = 0; i < Length; i++)
            {
                slotBacks[i] = Panel("Slot", root, TopRight, new Vector2(-(Length - 1 - i) * 112, 0), new Vector2(102, 100), Color.white);
                slots[i] = Label("", slotBacks[i].transform, Center, Vector2.zero, new Vector2(102, 100), 72, Brand.Ink, TextAnchor.MiddleCenter, true);
            }
            for (int i = 0; i < Keys.Length; i++)
            {
                char c = Keys[i];
                var b = Button(c == Erase ? "DEL" : c.ToString(), root, TopLeft, new Vector2(i % Columns * 105, -120 - i / Columns * 106), new Vector2(100, 98), c == Erase ? 34 : 50, Brand.Gunmetal, Color.white, () => { click(); Type(c); });
                keys[i] = b.GetComponent<Image>();
            }
        }

        public void Clear() { Text = ""; cursor = -1; saveIn = 0; Refresh(); }

        public void Type(char c)
        {
            if (c == Erase) Text = Text.Length > 0 ? Text.Substring(0, Text.Length - 1) : "";
            else if (Text.Length < Length && c >= 'A' && c <= 'Z') Text += c;
            saveIn = Text.Length == Length ? Grace : 0;
            Refresh();
        }

        public void Move(Vector2Int step)
        {
            if (cursor < 0) cursor = 0;
            else cursor = ((cursor % Columns + step.x + Columns) % Columns) + ((cursor / Columns - step.y + 3) % 3) * Columns;
            Refresh();
        }

        /// <summary>The first press shows the highlight, later ones use it. With all three letters in, it saves.</summary>
        public void Accept()
        {
            if (Text.Length == Length) Finish();
            else if (cursor < 0) Move(Vector2Int.zero);
            else Type(Keys[cursor]);
        }

        /// <summary>Saves whatever has been entered, if anything.</summary>
        public void Finish()
        {
            if (Text.Length == 0) return;
            string name = Text;
            Clear();
            done(name);
        }

        public void Tick(float dt) { if (saveIn > 0 && (saveIn -= dt) <= 0) Finish(); }

        void Refresh()
        {
            for (int i = 0; i < Length; i++)
            {
                slots[i].text = i < Text.Length ? Text[i].ToString() : "";
                slotBacks[i].color = i < Text.Length ? Brand.Hazard : i == Text.Length ? Color.white : new Color(1, 1, 1, 0.35f);
            }
            for (int i = 0; i < keys.Length; i++) keys[i].color = i == cursor ? Brand.Purple : Brand.Gunmetal;
        }
    }
}
