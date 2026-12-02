// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

public static class StandardUserProcess
{
    private const uint DisableMaxPrivilege = 0x1;
    private const uint CreateNewConsole = 0x10;
    private const uint UseShowWindow = 0x1;
    private const int TokenIntegrityLevel = 25;
    private const uint IntegrityGroup = 0x20;

    public static int Run(string executable, string commandLine)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var administrator = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        IntPtr administratorSid = AllocateSid(administrator);
        try
        {
            // Reuse the runner's user, profile and desktop so WPF and its worker
            // processes retain access to the workspace and the same session.
            var disabled = new SidAndAttributes { Sid = administratorSid };
            if (CreateRestrictedToken(identity.AccessToken, DisableMaxPrivilege, 1, ref disabled,
                0, IntPtr.Zero, 0, IntPtr.Zero, out var token) == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateRestrictedToken failed.");

            using (token)
            {
                SetMediumIntegrity(token);
                // Give the child its own hidden console. Console initialization on the
                // hosted runner can fail when its parent and child have different tokens.
                var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Flags = UseShowWindow };
                // Win32 may write into the command line while parsing the executable.
                if (CreateProcessAsUserW(token, executable, new StringBuilder(commandLine),
                    IntPtr.Zero, IntPtr.Zero, 0, CreateNewConsole, IntPtr.Zero, null,
                    ref startup, out var child) == 0)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateProcessAsUserW failed.");

                using var thread = new SafeWaitHandle(child.Thread, ownsHandle: true);
                using var process = new SafeWaitHandle(child.Process, ownsHandle: true);
                if (WaitForSingleObject(process, uint.MaxValue) != 0 ||
                    GetExitCodeProcess(process, out int exitCode) == 0)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Waiting for the test process failed.");
                return exitCode;
            }
        }
        finally { Marshal.FreeHGlobal(administratorSid); }
    }

    private static void SetMediumIntegrity(SafeAccessTokenHandle token)
    {
        var medium = new SecurityIdentifier("S-1-16-8192");
        int headerSize = Marshal.SizeOf<SidAndAttributes>();
        int size = headerSize + medium.BinaryLength;
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            // TOKEN_MANDATORY_LABEL consists of a SID_AND_ATTRIBUTES and the SID it points to.
            IntPtr sid = IntPtr.Add(buffer, headerSize);
            WriteSid(medium, sid);
            Marshal.StructureToPtr(new SidAndAttributes { Sid = sid, Attributes = IntegrityGroup }, buffer, false);
            if (SetTokenInformation(token, TokenIntegrityLevel, buffer, size) == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Setting medium token integrity failed.");
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static IntPtr AllocateSid(SecurityIdentifier value)
    {
        IntPtr pointer = Marshal.AllocHGlobal(value.BinaryLength);
        WriteSid(value, pointer);
        return pointer;
    }

    private static void WriteSid(SecurityIdentifier value, IntPtr pointer)
    {
        var bytes = new byte[value.BinaryLength];
        value.GetBinaryForm(bytes, 0);
        Marshal.Copy(bytes, 0, pointer, bytes.Length);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SidAndAttributes
    {
        public IntPtr Sid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        private IntPtr reserved, desktop, title;
        private uint x, y, xSize, ySize, xChars, yChars, fillAttribute;
        public uint Flags;
        private ushort showWindow, reservedSize;
        private IntPtr reservedBytes, standardInput, standardOutput, standardError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process, Thread;
        private uint processId, threadId;
    }

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int CreateRestrictedToken(SafeAccessTokenHandle original, uint flags,
        uint disableCount, ref SidAndAttributes disabled, uint deleteCount, IntPtr deleted,
        uint restrictCount, IntPtr restricted, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int SetTokenInformation(SafeAccessTokenHandle token, int informationClass, IntPtr information, int size);

    // PowerShell compiles this helper with Add-Type, which does not run LibraryImport generators.
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern int CreateProcessAsUserW(SafeAccessTokenHandle token, string executable,
        StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes, int inheritHandles,
        uint flags, IntPtr environment, string workingDirectory, ref StartupInfo startup, out ProcessInformation child);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern uint WaitForSingleObject(SafeWaitHandle process, uint milliseconds);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int GetExitCodeProcess(SafeWaitHandle process, out int exitCode);
}
