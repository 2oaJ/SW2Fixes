using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using SwiftlyS2.Shared.Memory;
using SwiftlyS2.Shared.Natives;

namespace Fixes;

[StructLayout(LayoutKind.Sequential)]
public struct CGcBanInformation_t
{
    public uint Reason;
    public double Unknown;
    public double Expiration;
    public uint AccountId;
}

public partial class Fixes
{
    private delegate void CheckSteamBanDelegate();

    private IUnmanagedFunction<CheckSteamBanDelegate>? _CheckSteamBanDelegate;
    private Guid? _checkSteamBanHookId;
    private IDisposable? _steamBanConfigSubscription;
    private nint addressGCBanInfo;

    public void InitGameBanFixes()
    {
        if (Core.ConVar.Find<bool>("cs2f_fix_game_bans") is not null
            || Core.ConVar.Find<bool>("cs2f_skip_steam_ban_refresh") is not null)
        {
            Core.Logger.LogInformation("[Fixes] 检测到 ZED-NativeFixes 原生 CheckSteamBan 接管，已自动跳过 GameBanFix Hook 避免双挂冲突。");
            return;
        }

        SetSteamBanFixEnabled(Config.CurrentValue.EnableSteamBanFix);
        _steamBanConfigSubscription = Config.OnChange((v, _) =>
        {
            var enabled = v.EnableSteamBanFix;
            Core.Scheduler.NextTick(() => SetSteamBanFixEnabled(enabled));
        });
    }

    private void UnloadGameBanFixes()
    {
        _steamBanConfigSubscription?.Dispose();
        _steamBanConfigSubscription = null;
        SetSteamBanFixEnabled(false);
    }

    private bool EnsureSteamBanFixResolved()
    {
        if (_CheckSteamBanDelegate != null && addressGCBanInfo != nint.Zero)
        {
            return true;
        }

        if (!Core.GameData.TryGetSignature("CheckSteamBan", out var checkSteamBanAddress) || checkSteamBanAddress == nint.Zero)
        {
            Core.Logger.LogError("无法解析签名 CheckSteamBan，已跳过 GameBanFix 挂钩。");
            return false;
        }

        if (!Core.GameData.TryGetSignature("CCSGameRules::m_mapGcBanInformation", out var gcBanInfoXref) || gcBanInfoXref == nint.Zero)
        {
            Core.Logger.LogError("无法解析签名 CCSGameRules::m_mapGcBanInformation，已跳过 GameBanFix 挂钩。");
            return false;
        }

        var resolvedAddress = Core.Memory.ResolveXrefAddress(gcBanInfoXref);
        if (resolvedAddress == nint.Zero)
        {
            Core.Logger.LogError("无法解析 CCSGameRules::m_mapGcBanInformation 的交叉引用地址，已跳过 GameBanFix 挂钩。");
            return false;
        }

        _CheckSteamBanDelegate = Core.Memory.GetUnmanagedFunctionByAddress<CheckSteamBanDelegate>(checkSteamBanAddress);
        addressGCBanInfo = resolvedAddress;
        return true;
    }

    private void SetSteamBanFixEnabled(bool enabled)
    {
        if (enabled == _checkSteamBanHookId.HasValue)
        {
            return;
        }

        if (!enabled)
        {
            if (_CheckSteamBanDelegate != null && _checkSteamBanHookId.HasValue)
            {
                _CheckSteamBanDelegate.RemoveHook(_checkSteamBanHookId.Value);
            }
            _checkSteamBanHookId = null;
            return;
        }

        if (!EnsureSteamBanFixResolved())
        {
            return;
        }

        _checkSteamBanHookId = _CheckSteamBanDelegate!.AddHook(next =>
        {
            unsafe
            {
                return () =>
                {
                    next()();

                    ref var gcBanInfoMap = ref Unsafe.AsRef<CUtlMap<uint, CGcBanInformation_t, uint>>((void*)addressGCBanInfo);

                    if (gcBanInfoMap.Count > 0)
                        gcBanInfoMap.RemoveAll();
                };
            }
        });
    }
}