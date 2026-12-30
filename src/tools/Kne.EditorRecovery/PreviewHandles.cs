// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using KNE;

namespace Kne.EditorRecovery;

internal static partial class Recovery
{
    // Retain the actual streams, not OS handle numbers which Windows can reuse.
    // The test must observe disposal before GC and must not close them itself.
    private sealed record PlayerPipes(Stream Input,Stream Output,Stream Error)
    {
        internal static PlayerPipes Observe(Workspace app)
        {
            var game=((IEnumerable<System.Diagnostics.Process>)Field(app,"games")!).Single();
            return new(game.StandardInput.BaseStream,game.StandardOutput.BaseStream,game.StandardError.BaseStream);
        }

        internal void CheckClosed(string stage) =>
            Check(!Input.CanWrite && !Output.CanRead && !Error.CanRead,"Open preview stream: "+stage);
    }
}

// Windows x64 probe only. Capture the handle table of this process, never
// enumerate other processes. Query types, not object names or file contents.
internal sealed class PreviewHandles : IDisposable
{
    private readonly StreamWriter report;
    private readonly Dictionary<int,string> types=[];
    private readonly byte[] buffer=new byte[Capacity];
    private const int Capacity=1024*1024;
    private const int EntrySize=40;
    private static readonly nint Self=new(-1);

    internal PreviewHandles(string root)
    {
        report=new(Path.Combine(root,"handles.csv"));
        report.WriteLine("cycle,stage,type,count");
    }

    internal void Record(int cycle,string stage)
    {
        // ProcessHandleInformation on x64 returns two ULONG_PTRs followed
        // by PROCESS_HANDLE_TABLE_ENTRY_INFO entries. Refuse truncated data.
        if(RuntimeInformation.ProcessArchitecture!=Architecture.X64) throw new PlatformNotSupportedException();
        int status=NtQueryInformationProcess(Self,51,buffer,Capacity,out var size);
        if(status!=0 || size<16 || size>Capacity) throw new InvalidOperationException($"Handle snapshot {status:X}");
        long count=BitConverter.ToInt64(buffer);
        if(count<1 || count>(size-16)/EntrySize) throw new InvalidDataException("Handle count");
        Dictionary<string,int> counts=[];
        for(int i=0;i<count;i++)
        {
            int entry=16+i*EntrySize;
            nint handle=(nint)BitConverter.ToInt64(buffer,entry);
            int index=BitConverter.ToInt32(buffer,entry+28);
            if(!types.TryGetValue(index,out var name))
            {
                // A background thread can close a handle after the snapshot.
                // Retry a later entry of that type if the query fails.
                nint info=Marshal.AllocHGlobal(4096);
                try
                {
                    if(NtQueryObject(handle,2,info,4096,out _)==0)
                        name=types[index]=Marshal.PtrToStringUni(Marshal.ReadIntPtr(info,8),Marshal.ReadInt16(info)/2);
                    else name="Unknown";
                }
                finally { Marshal.FreeHGlobal(info); }
            }
            if(name=="File" && GetFileType(handle)==3) name="Pipe";
            counts[name]=counts.GetValueOrDefault(name)+1;
        }
        foreach(var (name,n) in counts) report.WriteLine($"{cycle},{stage},{name},{n}");
        report.Flush();
    }

    public void Dispose() => report.Dispose();

    [DllImport("kernel32")] private static extern uint GetFileType(nint handle);
    [DllImport("ntdll")] private static extern int NtQueryInformationProcess(nint process,int kind,[Out] byte[] data,int bytes,out int size);
    [DllImport("ntdll")] private static extern int NtQueryObject(nint handle,int kind,nint data,int bytes,out int size);
}
