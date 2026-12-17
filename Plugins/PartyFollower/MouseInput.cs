// <copyright file="MouseInput.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PartyFollower
{
    using System.Runtime.InteropServices;

    /// <summary>
    ///     Real cursor move + left click via user32 (the game window must be foreground).
    /// </summary>
    internal static class MouseInput
    {
        private const int MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const int MOUSEEVENTF_LEFTUP = 0x0004;

        public static void ClickAt(int screenX, int screenY)
        {
            SetCursorPos(screenX, screenY);
            mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0);
            mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, 0);
        }

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        private static extern void mouse_event(int dwFlags, int dx, int dy, int cButtons, int dwExtraInfo);
    }
}
