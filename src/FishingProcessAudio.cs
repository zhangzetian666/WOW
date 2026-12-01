using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
namespace WoWProbe
{
    public sealed partial class WindowsFishingAudioCapture
    {
        // Microsoft process-loopback API: include the selected PID and its
        // descendants. No device routing, driver installation or game injection.
        static readonly object activationGate=new object();static AudioActivation pendingActivation;
        public static bool SupportsProcessLoopback(uint major,uint build){return major>=10&&build>=20348;}
        static void RequireProcessLoopbackSupport(){var version=new OsVersion{Size=Marshal.SizeOf(typeof(OsVersion))};Check(RtlGetVersion(ref version));if(!SupportsProcessLoopback(version.Major,version.Build))throw new PlatformNotSupportedException("仅游戏声音采集需要Windows 10内部版本20348或更新版本（含Windows 11）；不会退回系统混音。");}
        internal static byte[] ProcessCaptureFormat(){var b=new byte[18];BitConverter.GetBytes((ushort)3).CopyTo(b,0);BitConverter.GetBytes((ushort)2).CopyTo(b,2);BitConverter.GetBytes(48000).CopyTo(b,4);BitConverter.GetBytes(384000).CopyTo(b,8);BitConverter.GetBytes((ushort)8).CopyTo(b,12);BitConverter.GetBytes((ushort)32).CopyTo(b,14);return b;}
        static IAudioClient ActivateProcessAudio(uint pid,Func<bool> cancelled)
        {
            AudioActivation request;lock(activationGate){if(pendingActivation!=null&&!pendingActivation.Done)throw new InvalidOperationException("上次游戏音频初始化仍等待Windows回调，请稍后重试。");request=new AudioActivation(pid);pendingActivation=request;}
            try{
                request.Start();var timer=Stopwatch.StartNew();while(!request.Done){if(cancelled())throw new OperationCanceledException("游戏音频初始化已取消。");if(timer.ElapsedMilliseconds>=10000)throw new TimeoutException("Windows未在10秒内完成游戏音频初始化；不会退回系统混音。");Thread.Sleep(20);}
                return request.Take();
            }finally{request.Abandon();lock(activationGate)if(request.Done&&ReferenceEquals(pendingActivation,request))pendingActivation=null;}
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct OsVersion{public int Size;public uint Major,Minor,Build,Platform;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string ServicePack;}
        [DllImport("ntdll.dll",CharSet=CharSet.Unicode)]static extern int RtlGetVersion(ref OsVersion version);
        [DllImport("Mmdevapi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int ActivateAudioInterfaceAsync(string path,ref Guid iid,IntPtr parameters,IAudioActivationCallback callback,out IAudioActivationOperation operation);
        [ComImport,Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]public interface IAudioActivationOperation{[PreserveSig]int GetActivateResult(out int result,[MarshalAs(UnmanagedType.IUnknown)]out object instance);}
        [ComVisible(true),Guid("41D949AB-9862-444A-80F6-C261334DA5EB"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]public interface IAudioActivationCallback{[PreserveSig]int ActivateCompleted(IAudioActivationOperation operation);}
        [ComVisible(true),Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]public interface IAudioAgile{}
        [ComVisible(true),ClassInterface(ClassInterfaceType.None)]public sealed class AudioActivation:IAudioActivationCallback,IAudioAgile
        {
            readonly object gate=new object();IntPtr blob,variant;IAudioActivationOperation operation;IAudioClient client;Exception failure;bool done,abandoned;
            public bool Done{get{lock(gate)return done;}}
            public AudioActivation(uint pid){blob=Marshal.AllocHGlobal(12);Marshal.WriteInt32(blob,0,1);Marshal.WriteInt32(blob,4,checked((int)pid));Marshal.WriteInt32(blob,8,0);int size=IntPtr.Size==8?24:16;variant=Marshal.AllocHGlobal(size);for(int i=0;i<size;i++)Marshal.WriteByte(variant,i,0);Marshal.WriteInt16(variant,0,65);Marshal.WriteInt32(variant,8,12);Marshal.WriteIntPtr(variant,IntPtr.Size==8?16:12,blob);}
            public void Start(){lock(gate){try{Guid id=new Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");Check(ActivateAudioInterfaceAsync("VAD\\Process_Loopback",ref id,variant,this,out operation));}catch(Exception e){failure=e;done=true;Free();throw;}}}
            public int ActivateCompleted(IAudioActivationOperation op){lock(gate){try{int result;object value;Check(op.GetActivateResult(out result,out value));if(result<0){Release(value);Check(result);}if(abandoned)Release(value);else client=(IAudioClient)value;}catch(Exception e){failure=e;}finally{done=true;Free();}}return 0;}
            internal IAudioClient Take(){lock(gate){if(failure!=null)throw new InvalidOperationException("无法启用仅游戏声音采集。",failure);if(client==null)throw new InvalidOperationException("Windows未返回游戏音频接口。");var value=client;client=null;return value;}}
            public void Abandon(){lock(gate){abandoned=true;if(done){Release(client);client=null;Free();}}}
            void Free(){if(blob!=IntPtr.Zero){Marshal.FreeHGlobal(blob);blob=IntPtr.Zero;}if(variant!=IntPtr.Zero){Marshal.FreeHGlobal(variant);variant=IntPtr.Zero;}if(operation!=null){Release(operation);operation=null;}}
        }
    }
}
