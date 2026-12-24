using System;
using System.Runtime.InteropServices;

namespace OpenScape;

// Live values for page elements. Also used by Page Creator, which runs without the island services.
internal static class PageReadings
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length,Load;
        public ulong TotalPhysical,AvailablePhysical,TotalPage,AvailablePage,TotalVirtual,AvailableVirtual,AvailableExtended;
    }
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle,out long kernel,out long user);

    internal static string Memory()
    {
        var status=new MemoryStatus{Length=(uint)Marshal.SizeOf<MemoryStatus>()};
        return GlobalMemoryStatusEx(ref status)?"Memory "+status.Load+"%":"Memory unavailable";
    }
    internal static string Battery()
    {
        var power=System.Windows.Forms.SystemInformation.PowerStatus;
        if(power.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) || power.BatteryLifePercent>1)return "No battery";
        string value="Battery "+Math.Round(power.BatteryLifePercent*100)+"%";
        return power.PowerLineStatus==System.Windows.Forms.PowerLineStatus.Online?value+" · plugged in":value;
    }
    // The load is measured between two reads.
    internal sealed class Cpu
    {
        private long idle,total;
        internal string Read()
        {
            if(!GetSystemTimes(out long i,out long k,out long u))return "CPU unavailable";
            long previousIdle=idle,previousTotal=total;idle=i;total=k+u;
            if(previousTotal==0 || total<=previousTotal)return "CPU …";
            return "CPU "+Math.Clamp((int)Math.Round(100.0*(total-previousTotal-(idle-previousIdle))/(total-previousTotal)),0,100)+"%";
        }
    }
}
