using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace OrionClient.Utility
{
    public static class RobloxHandleCloser
    {
        private const int SystemExtendedHandleInformation = 64;
        private const int ObjectTypeInformation = 2;
        private const int ObjectNameInformation = 1;
        private const int STATUS_INFO_LENGTH_MISMATCH = unchecked((int)0xC0000004);

        private const uint PROCESS_DUP_HANDLE = 0x0040;
        private const uint PROCESS_QUERY_INFORMATION = 0x0400;

        private const uint DUPLICATE_CLOSE_SOURCE = 0x00000001;
        private const uint DUPLICATE_SAME_ACCESS = 0x00000002;

        [DllImport("ntdll.dll")]
        private static extern int NtQuerySystemInformation(int SystemInformationClass, IntPtr SystemInformation, int SystemInformationLength, out int ReturnLength);

        [DllImport("ntdll.dll")]
        private static extern int NtQueryObject(IntPtr Handle, int ObjectInformationClass, IntPtr ObjectInformation, int ObjectInformationLength, out int ReturnLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint processAccess, bool bInheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DuplicateHandle(IntPtr hSourceProcessHandle, IntPtr hSourceHandle, IntPtr hTargetProcessHandle, out IntPtr lpTargetHandle, uint dwDesiredAccess, bool bInheritHandle, uint dwOptions);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [StructLayout(LayoutKind.Sequential)]
        private struct UNICODE_STRING
        {
            public ushort Length;
            public ushort MaximumLength;
            public IntPtr Buffer;
        }

        public static int CloseSingletonHandles()
        {
            const string LOG_IDENT = "RobloxHandleCloser::CloseSingletonHandles";
            int closedCount = 0;

            var targetProcesses = new Dictionary<int, IntPtr>();
            foreach (var name in new[] { "RobloxPlayerBeta", "RobloxStudioBeta" })
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try
                    {
                        IntPtr hProc = OpenProcess(PROCESS_DUP_HANDLE | PROCESS_QUERY_INFORMATION, false, p.Id);
                        if (hProc != IntPtr.Zero)
                            targetProcesses[p.Id] = hProc;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }

            if (targetProcesses.Count == 0)
                return 0;

            IntPtr hCurrentProcess = GetCurrentProcess();
            int length = 0x100000;
            IntPtr buffer = Marshal.AllocHGlobal(length);

            try
            {
                int status = NtQuerySystemInformation(SystemExtendedHandleInformation, buffer, length, out int returnLength);
                while (status == STATUS_INFO_LENGTH_MISMATCH)
                {
                    Marshal.FreeHGlobal(buffer);
                    length = returnLength + 0x40000;
                    buffer = Marshal.AllocHGlobal(length);
                    status = NtQuerySystemInformation(SystemExtendedHandleInformation, buffer, length, out returnLength);
                }

                if (status != 0)
                {
                    App.Logger.WriteLine(LOG_IDENT, $"NtQuerySystemInformation returned 0x{status:X8}");
                    return 0;
                }

                long handleCount = Marshal.ReadInt64(buffer);
                IntPtr current = buffer + 16; // Skip NumberOfHandles (8) + Reserved (8)

                for (long i = 0; i < handleCount; i++)
                {
                    long pidLong = Marshal.ReadInt64(current + 8);
                    int pid = (int)pidLong;

                    if (targetProcesses.TryGetValue(pid, out IntPtr hSourceProcess))
                    {
                        IntPtr rawHandle = (IntPtr)Marshal.ReadInt64(current + 16);

                        if (DuplicateHandle(hSourceProcess, rawHandle, hCurrentProcess, out IntPtr localHandle, 0, false, DUPLICATE_SAME_ACCESS))
                        {
                            try
                            {
                                IntPtr typeBuf = Marshal.AllocHGlobal(1024);
                                try
                                {
                                    if (NtQueryObject(localHandle, ObjectTypeInformation, typeBuf, 1024, out _) == 0)
                                    {
                                        var typeStr = Marshal.PtrToStructure<UNICODE_STRING>(typeBuf);
                                        string typeName = typeStr.Buffer != IntPtr.Zero && typeStr.Length > 0 ? Marshal.PtrToStringUni(typeStr.Buffer, typeStr.Length / 2) : "";

                                        if (typeName == "Mutant" || typeName == "Event")
                                        {
                                            IntPtr nameBuf = Marshal.AllocHGlobal(2048);
                                            try
                                            {
                                                if (NtQueryObject(localHandle, ObjectNameInformation, nameBuf, 2048, out _) == 0)
                                                {
                                                    var nameStr = Marshal.PtrToStructure<UNICODE_STRING>(nameBuf);
                                                    string name = nameStr.Buffer != IntPtr.Zero && nameStr.Length > 0 ? Marshal.PtrToStringUni(nameStr.Buffer, nameStr.Length / 2) : "";

                                                    if (!string.IsNullOrEmpty(name) &&
                                                        (name.EndsWith("ROBLOX_singletonMutex", StringComparison.OrdinalIgnoreCase) ||
                                                         name.EndsWith("ROBLOX_singletonEvent", StringComparison.OrdinalIgnoreCase)))
                                                    {
                                                        App.Logger.WriteLine(LOG_IDENT, $"Closing {typeName} '{name}' in Roblox PID {pid}");

                                                        // Close handle in the target Roblox process
                                                        if (DuplicateHandle(hSourceProcess, rawHandle, IntPtr.Zero, out _, 0, false, DUPLICATE_CLOSE_SOURCE))
                                                        {
                                                            closedCount++;
                                                        }
                                                    }
                                                }
                                            }
                                            finally
                                            {
                                                Marshal.FreeHGlobal(nameBuf);
                                            }
                                        }
                                    }
                                }
                                finally
                                {
                                    Marshal.FreeHGlobal(typeBuf);
                                }
                            }
                            catch { }
                            finally
                            {
                                CloseHandle(localHandle);
                            }
                        }
                    }

                    current += 32;
                }
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine(LOG_IDENT, $"Error scanning handles: {ex.Message}");
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
                foreach (var kvp in targetProcesses)
                {
                    CloseHandle(kvp.Value);
                }
            }

            if (closedCount > 0)
                App.Logger.WriteLine(LOG_IDENT, $"Successfully closed {closedCount} singleton handle(s) in Roblox");

            return closedCount;
        }
    }
}
