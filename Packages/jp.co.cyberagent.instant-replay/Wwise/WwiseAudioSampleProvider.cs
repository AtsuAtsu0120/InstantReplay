using System;
using System.Buffers;
using System.Diagnostics;
using System.Threading;
using AkUnitySoundEngineAlias =
#if WWISE_2024_OR_LATER
    AkUnitySoundEngine
#else
    AkSoundEngine
#endif
    ;

namespace InstantReplay.Wwise
{
    public class WwiseAudioSampleProvider : IAudioSampleProvider
    {
        private readonly ulong _outputDeviceId;
        private readonly Action _updateDelegate;

        private readonly Stopwatch _stopwatch = new();
        private int _isDisposed;

        public WwiseAudioSampleProvider(ulong? outputDeviceId = null)
        {
            _outputDeviceId = outputDeviceId ??
                              AkUnitySoundEngineAlias.GetOutputID(AkUnitySoundEngineAlias.AK_INVALID_UNIQUE_ID, 0);
            if (!AkUnitySoundEngineAlias.IsInitialized())
                throw new InvalidOperationException("Wwise sound engine is not initialized.");

            SampleRate = AkUnitySoundEngineAlias.GetSampleRate();
            using var channelConfig = new AkChannelConfig();
            using var audioSinkCapabilities = new Ak3DAudioSinkCapabilities();
            AkUnitySoundEngineAlias.GetOutputDeviceConfiguration(_outputDeviceId, channelConfig, audioSinkCapabilities);
            Channels = channelConfig.uNumChannels;

            AkUnitySoundEngineAlias.ClearCaptureData();
            AkUnitySoundEngineAlias.StartDeviceCapture(_outputDeviceId);
            _stopwatch.Start();

            PlayerLoopEntryPoint.OnAfterUpdate += _updateDelegate = () =>
            {
                var sampleCount = AkUnitySoundEngineAlias.UpdateCaptureSampleCount(_outputDeviceId);

                var array = ArrayPool<float>.Shared.Rent(checked((int)sampleCount));
                try
                {
                    var count = AkUnitySoundEngineAlias.GetCaptureSamples(_outputDeviceId, array, (uint)array.Length);

                    // use elapsed real time instead of the captured-sample count, which lags real time
                    // when capture under-delivers and makes AudioTemporalAdjuster drop the whole stream
                    var time = _stopwatch.Elapsed.TotalSeconds;

                    OnProvideAudioSamples?.Invoke(array.AsSpan(0, checked((int)count)), (int)Channels, (int)SampleRate,
                        time);
                }
                finally
                {
                    ArrayPool<float>.Shared.Return(array);
                }
            };
        }

        public uint Channels { get; }
        public uint SampleRate { get; }
        public event IAudioSampleProvider.ProvideAudioSamples OnProvideAudioSamples;

        public void Dispose()
        {
            if (!DisposeCore()) return;
            PlayerLoopEntryPoint.OnAfterUpdate -= _updateDelegate;
        }

        ~WwiseAudioSampleProvider()
        {
            DisposeCore();
        }

        private bool DisposeCore()
        {
            if (Interlocked.CompareExchange(ref _isDisposed, 1, 0) != 0) return false;
            _stopwatch.Stop();
            AkUnitySoundEngineAlias.StopDeviceCapture(_outputDeviceId);
            return true;
        }
    }
}
