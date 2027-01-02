using System;
using System.Collections.Generic;
using System.Windows.Automation;

namespace Cxt1024Bridge
{
    // Only the 22E4 workspace layer uses visual positions. The ordinary
    // conversation slots, Bot holds and other devices remain independent.
    internal sealed partial class ActionEngine
    {
        internal Func<IntPtr, long, EncoderGesture, bool> WorkspaceChooserInput;
        internal Action<IntPtr, long, double, OrcaDesktop.TabStrip> WorkspaceChooserRequested;

        internal static bool IsWorkspaceDial(string device, int layer, int encoder)
        {
            return IsOrcaLayer(layer) && device == "pro22" && layer == 2 && encoder == 1;
        }

        private void QueueWorkspaceTab(int slot, IntPtr window, long generation, double received)
        {
            var current = InputContextGuard(window, generation);
            Func<bool> valid = () => WindowsControllerClock.Now <= received + 0.5 && current();
            EnqueueForContext(window, generation, delegate
            {
                if (valid()) OrcaDesktop.SelectTab(window, OrcaDesktop.ReadTabs(window), slot - 1, valid);
            });
        }

        private void OrcaWorkspaceLeft(int key, IntPtr window, long generation, double deadline)
        {
            var current = InputContextGuard(window, generation);
            Func<bool> valid = () => WindowsControllerClock.Now <= deadline && current();
            if (!valid() || window != OrcaDesktop.Window()) return;
            switch (key)
            {
                case 3: case 4: OrcaDesktop.ScrollConversationEdge(window, key == 4, valid); break;
                case 5: case 6: OrcaDesktop.AdjacentTab(window, key == 6, valid); break;
                case 7: OrcaDesktop.OpenModelMenu(window, valid); break;
            }
        }

        private void WorkspaceDial(EncoderGesture gesture, IntPtr window, long generation, double deadline)
        {
            var current = InputContextGuard(window, generation);
            Func<bool> valid = () => WindowsControllerClock.Now <= deadline && current();
            if (gesture == EncoderGesture.Press)
            {
                EnqueueForContext(window, generation, delegate
                {
                    if (!PrepareDesktopShortcut(2, window, generation, deadline) || !valid()) return;
                    var strip = OrcaDesktop.ReadTabs(window);
                    if (strip != null && valid() && WorkspaceChooserRequested != null)
                        WorkspaceChooserRequested(window, generation, deadline, strip);
                });
                return;
            }
            _dispatcher.EnqueueOrcaTurn(window, generation, 0, 2, 1, gesture, steps =>
            {
                if (PrepareDesktopShortcut(2, window, generation, deadline) && valid())
                    OrcaDesktop.AdjacentTab(window, gesture == EncoderGesture.Clockwise, valid, steps);
            });
        }
    }

    internal static partial class OrcaDesktop
    {
        internal static List<WindowsChooserRecord> WorkspaceRows(TabStrip strip)
        {
            var rows = new List<WindowsChooserRecord>();
            for (int i = 0; i < strip.Titles.Length; i++)
                rows.Add(new WindowsChooserRecord { Kind = "tab", TabIndex = i,
                    Title = (i + 1).ToString("00") + "    " + strip.Titles[i] });
            return rows;
        }

        // Re-resolve on the dispatcher after returning focus. Never select a
        // different tab that took the chosen position while the list was open.
        internal static bool ConfirmTab(IntPtr window, TabStrip original, int index, Func<bool> valid)
        {
            if (!valid() || index < 0 || index >= original.Tabs.Length) return false;
            try
            {
                var now = ReadTabs(window);
                return now != null && index < now.Tabs.Length &&
                    Automation.Compare(original.Tabs[index], now.Tabs[index]) &&
                    SelectTab(window, now, index, valid);
            }
            catch (ElementNotAvailableException) { return false; }
        }
    }
}
