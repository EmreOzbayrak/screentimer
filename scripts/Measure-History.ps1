param([string]$BuildDirectory='dist',[int]$Sessions=12000,[int]$Cycles=30)
$ErrorActionPreference='Stop'
$root=Join-Path $PSScriptRoot '..'
$exe=(Resolve-Path (Join-Path $root "$BuildDirectory\ScreenTime.exe")).Path
$folder=Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString("N"))
$source=@'
using System;
using System.IO;
using System.Diagnostics;
using ScreenTime;

public static class HistoryBenchmark
{
    public static void Main(string[] args)
    {
        string path=args[0];
        int sessions=int.Parse(args[1]),cycles=int.Parse(args[2]);
        var state=new State();
        var store=new HistoryStore(path);
        for(int i=0;i<sessions;i++)
        {
            var end=DateTime.Today.AddDays(-(i/100)).AddHours(12);
            ResourceMonitor.Accumulate(state,new ResourceInterval{
                App="demo"+(i%100),SessionId="s"+i,Seconds=5,End=end,Gpu=22,PrivateMemoryMb=400,
                CpuSeconds=2,CpuCapacitySeconds=40,SystemCpu=40,SystemMemoryMb=9000,SystemGpu=50,RamClock=3200});
        }
        store.Save(state);
        long memory=GC.GetTotalMemory(true);
        var watch=Stopwatch.StartNew();
        for(int i=0;i<cycles;i++)
        {
            state.Sessions[sessions-1].RunningSeconds+=5;
            store.Save(store.Snapshot(state));
        }
        watch.Stop();
        long delta=GC.GetTotalMemory(true)-memory;
        var restored=new HistoryStore(path).Load();
        if(restored.Sessions.Count!=sessions || restored.Sessions[sessions-1].RunningSeconds!=5+5*cycles)
            throw new Exception("Session round trip failed.");
        Console.WriteLine("{0} sessions, {1} saves, average {2:0.0} ms, managed memory change {3:0.0} MiB, database {4:0.0} MiB",sessions,cycles,watch.Elapsed.TotalMilliseconds/cycles,delta/1048576.0,new FileInfo(store.Path).Length/1048576.0);
    }
}
'@
New-Item -ItemType Directory -Path $folder | Out-Null
try {
    $source | Set-Content -LiteralPath (Join-Path $folder 'Measure.cs') -Encoding UTF8
    Copy-Item -LiteralPath $exe -Destination $folder
    $runner=Join-Path $folder 'Measure.exe'
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ "/out:$runner" "/r:$exe" (Join-Path $folder 'Measure.cs')
    if($LASTEXITCODE){throw 'Benchmark compilation failed'}
    & $runner $folder $Sessions $Cycles
    if($LASTEXITCODE){throw 'Benchmark failed'}
}
finally { if(Test-Path -LiteralPath $folder){Remove-Item -LiteralPath $folder -Recurse -Force} }
