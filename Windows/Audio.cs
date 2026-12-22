using System.Runtime.InteropServices;

namespace StreamyDeckyDuck.Windows;

/// <summary>Volume and mute of the default speakers, through Windows Core Audio.</summary>
internal static class Audio
{
    private const int NoDevice = unchecked((int)0x80070490);

    public static AudioState? Read() => WithSpeakers<AudioState?>(speakers =>
    {
        speakers.GetMasterVolumeLevelScalar(out var volume);
        speakers.GetMute(out var muted);
        return new AudioState(volume, muted);
    });

    public static void Set(AudioState state) => WithSpeakers<object?>(speakers =>
    {
        var context = Guid.Empty;
        speakers.SetMute(state.Muted, in context);
        speakers.SetMasterVolumeLevelScalar(state.Volume, in context);
        return null;
    });

    private static T? WithSpeakers<T>(Func<IAudioEndpointVolume, T> use)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        IMMDevice? device = null;
        object? speakers = null;
        try
        {
            const int playback = 0, multimedia = 1, anyContext = 23;
            var result = enumerator.GetDefaultAudioEndpoint(playback, multimedia, out device);
            if (result == NoDevice)
            {
                return default;
            }

            Marshal.ThrowExceptionForHR(result);
            var interfaceId = typeof(IAudioEndpointVolume).GUID;
            device!.Activate(in interfaceId, anyContext, 0, out speakers);
            return use((IAudioEndpointVolume)speakers);
        }
        finally
        {
            foreach (var item in new[] { speakers, device, enumerator })
            {
                if (item is not null)
                {
                    Marshal.ReleaseComObject(item);
                }
            }
        }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints();
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice? device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(in Guid interfaceId, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    // Methods must stay in this order; the ones without parameters are not used.
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify();
        void UnregisterControlChangeNotify();
        void GetChannelCount();
        void SetMasterVolumeLevel();
        void SetMasterVolumeLevelScalar(float level, in Guid context);
        void GetMasterVolumeLevel();
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel();
        void SetChannelVolumeLevelScalar();
        void GetChannelVolumeLevel();
        void GetChannelVolumeLevelScalar();
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, in Guid context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }
}
