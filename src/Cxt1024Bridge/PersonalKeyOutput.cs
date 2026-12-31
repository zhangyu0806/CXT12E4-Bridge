using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace Cxt1024Bridge
{
    internal static partial class InputSender
    {
        private static void Pair(List<NativeMethods.Input> inputs, int key)
        {
            inputs.Add(Keyboard(key, false));
            inputs.Add(Keyboard(key, true));
        }

        internal static bool Held(int vk) { return (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0; }
        internal static int Modifiers()
        {
            return (Held(Vk.Shift) ? PersonalKeys.Shift : 0) | (Held(Vk.Control) ? PersonalKeys.Ctrl : 0)
                | (Held(Vk.Alt) ? PersonalKeys.Alt : 0) | (Held(Vk.LeftWindows) || Held(0x5C) ? PersonalKeys.Win : 0);
        }

        internal static void Click(bool right)
        {
            var inputs = new List<NativeMethods.Input>();
            ClickPair(inputs, right);
            SendKeyboard(inputs.ToArray());
        }
        private static void ClickPair(List<NativeMethods.Input> inputs, bool right)
        {
            uint down = right ? 8u : 2u;
            inputs.Add(new NativeMethods.Input { Type = NativeMethods.InputMouse,
                Union = new NativeMethods.InputUnion { Mouse = new NativeMethods.MouseInput { Flags = down } } });
            inputs.Add(new NativeMethods.Input { Type = NativeMethods.InputMouse,
                Union = new NativeMethods.InputUnion { Mouse = new NativeMethods.MouseInput { Flags = down * 2 } } });
        }

        internal static NativeMethods.Input[] PersonalBatch(int action, int key, int alt, DateTime now)
        {
            var inputs = new List<NativeMethods.Input>();
            // Mask the menu accelerator, release Alt for the replacement stroke,
            // then restore the original side. All edges travel in one batch.
            if (alt != 0)
            {
                Pair(inputs, 0xE8);
                inputs.Add(Keyboard(alt, true));
            }
            if (action > 0) Pair(inputs, action);
            else if (action == PersonalKeys.SelectEnd)
            {
                inputs.Add(Keyboard(Vk.LeftShift, false));
                Pair(inputs, Vk.End);
                inputs.Add(Keyboard(Vk.LeftShift, true));
            }
            else if (action == PersonalKeys.ToggleCaps) Pair(inputs, PersonalKeys.Caps);
            else if (action == PersonalKeys.Click || action == PersonalKeys.RightClick)
                ClickPair(inputs, action == PersonalKeys.RightClick);
            else if (action == PersonalKeys.ExpandErr || action == PersonalKeys.ExpandTime)
            {
                bool err = action == PersonalKeys.ExpandErr;
                for (int i = 0; i < (err ? 3 : 2); i++) Pair(inputs, Vk.Back);
                foreach (char c in err ? "E.R." : PersonalKeys.Timestamp(now))
                {
                    inputs.Add(Unicode(c, false)); inputs.Add(Unicode(c, true));
                }
                // AHK replacement hotstrings keep their end char. The sj
                // function hotstring consumed it; don't submit a chat on Enter.
                if (err) Pair(inputs, key);
            }
            if (alt != 0)
            {
                inputs.Add(Keyboard(alt, false));
                Pair(inputs, 0xE8);
            }
            return inputs.ToArray();
        }

        internal static void SendPersonal(int action, int key, bool useAlt)
        {
            int alt = useAlt ? (Held(Vk.LeftAlt) ? Vk.LeftAlt : 0xA5) : 0;
            SendKeyboard(PersonalBatch(action, key, alt, DateTime.Now));
        }
    }
}
