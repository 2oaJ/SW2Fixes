using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using SwiftlyS2.Shared.Memory;
using SwiftlyS2.Shared.Natives;

namespace Fixes;

[StructLayout(LayoutKind.Sequential)]
public struct InputData_t
{
    public nint Activator;
    public nint Caller;
    public CVariant<CVariantDefaultAllocator> Value;
    public int OutputID;
}

public partial class Fixes
{
    private unsafe delegate nint CBaseFilter_InputTestActivatorDelegateLinux(nint pEntity, InputData_t* inputData);

    private IUnmanagedFunction<CBaseFilter_InputTestActivatorDelegateLinux>? _CBaseFilter_InputTestActivatorDelegateLinux;
    private bool enableInputActivatorCrashFix = false;

    public void InitInputActivatorCrashFix()
    {
        if (Core.ConVar.Find<bool>("cs2f_fix_filter_activator_crash") is not null)
        {
            Core.Logger.LogInformation("[Fixes] 检测到 ZED-NativeFixes 原生 InputTestActivator 接管，已自动跳过 InputActivatorCrashFix Hook 避免双挂冲突。");
            return;
        }

        enableInputActivatorCrashFix = Config.CurrentValue.EnableInputActivatorCrashFix;
        Config.OnChange((v, _) =>
        {
            enableInputActivatorCrashFix = v.EnableInputActivatorCrashFix;
        });

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return;
        }

        if (!Core.GameData.TryGetSignature("CBaseFilter::InputTestActivator", out var inputTestActivatorAddress) || inputTestActivatorAddress == nint.Zero)
        {
            Core.Logger.LogError("无法解析签名 CBaseFilter::InputTestActivator，已跳过 InputActivatorCrashFix 挂钩。");
            return;
        }

        _CBaseFilter_InputTestActivatorDelegateLinux = Core.Memory.GetUnmanagedFunctionByAddress<CBaseFilter_InputTestActivatorDelegateLinux>(
            inputTestActivatorAddress
        );

        _CBaseFilter_InputTestActivatorDelegateLinux.AddHook(next =>
        {
            unsafe
            {
                return (pEntity, inputData) =>
                {
                    if (enableInputActivatorCrashFix)
                    {
                        if (inputData->Activator == 0) return 0;
                    }

                    return next()(pEntity, inputData);
                };
            }
        });
    }
}