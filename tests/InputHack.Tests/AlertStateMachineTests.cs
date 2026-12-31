using InputHack;
using Xunit;

namespace InputHack.Tests;

public class AlertStateMachineTests
{
    private const double Change = 0.5;   // BusyThreshold(0.005) 이상
    private const double Quiet = 0.001;  // BusyThreshold 미만

    private static long Sec(double seconds) => TimeSpan.FromSeconds(seconds).Ticks;

    private static AlertStateMachine CreateSettled(
        double threshold = 0.005, int busySamples = 2, double settleSeconds = 4,
        double minBeforeBusySeconds = 1)
        => new(new AlertStateMachineOptions
        {
            BusyThreshold = threshold,
            BusySamples = busySamples,
            SettleDuration = TimeSpan.FromSeconds(settleSeconds),
            MinBeforeBusy = TimeSpan.FromSeconds(minBeforeBusySeconds),
        });

    private static AlertStateMachine CreateChanged(int changedSamples = 2, double cooldownSeconds = 4)
        => new(new AlertStateMachineOptions
        {
            Mode = AlertMode.Changed,
            ChangedSamples = changedSamples,
            ChangedCooldown = TimeSpan.FromSeconds(cooldownSeconds),
        });

    // ① 변화 없음 → Idle 유지
    [Fact]
    public void QuietSamples_NeverEnterBusyOrSettle()
    {
        var machine = CreateSettled();
        int settled = 0;
        machine.Settled += () => settled++;

        for (int i = 0; i < 20; i++)
            machine.OnSample(i == 0 ? Change : Quiet, Sec(i)); // 첫 샘플이 크게 변해도 기준 프레임으로만 처리

        Assert.Equal(AlertState.Idle, machine.State);
        Assert.Equal(0, settled);
    }

    // ② N-1회 변화 → Idle 유지
    [Fact]
    public void FewerThanBusySamples_StaysIdle()
    {
        var machine = CreateSettled(busySamples: 3);
        machine.OnSample(Quiet, Sec(0));  // 기준
        machine.OnSample(Change, Sec(1));
        machine.OnSample(Change, Sec(2)); // 2회(N-1)만 변화

        Assert.Equal(AlertState.Idle, machine.State);

        machine.OnSample(Quiet, Sec(3));  // 변화가 끊기면 연속 카운트 초기화
        machine.OnSample(Change, Sec(4));
        machine.OnSample(Change, Sec(5));

        Assert.Equal(AlertState.Idle, machine.State);
    }

    // ③ N회 연속 변화 → Busy
    [Fact]
    public void ConsecutiveChanges_EnterBusy()
    {
        var machine = CreateSettled();
        machine.OnSample(Quiet, Sec(0));
        machine.OnSample(Change, Sec(1));
        Assert.Equal(AlertState.Idle, machine.State);

        machine.OnSample(Change, Sec(2));
        Assert.Equal(AlertState.Busy, machine.State);
    }

    // ④ Busy 후 3초 미만 정지 → Busy 유지
    [Fact]
    public void QuietUnderSettleDuration_StaysBusyWithoutEvent()
    {
        var machine = CreateSettled();
        int settled = 0;
        machine.Settled += () => settled++;

        machine.OnSample(Quiet, Sec(0));
        machine.OnSample(Change, Sec(1));
        machine.OnSample(Change, Sec(2)); // Busy 진입 (마지막 변화 t=2)
        machine.OnSample(Quiet, Sec(3));  // 정지 1초
        machine.OnSample(Quiet, Sec(4));  // 정지 2초
        machine.OnSample(Quiet, Sec(5));  // 정지 3초

        Assert.Equal(AlertState.Busy, machine.State);
        Assert.Equal(0, settled);
    }

    // ⑤ 4초 무변화 → Settled 1회 발생 후 Idle
    [Fact]
    public void QuietForSettleDuration_RaisesSettledOnceAndReturnsToIdle()
    {
        var machine = CreateSettled();
        int settled = 0;
        AlertState stateInCallback = AlertState.Idle;
        machine.Settled += () =>
        {
            settled++;
            stateInCallback = machine.State;
        };

        machine.OnSample(Quiet, Sec(0));
        machine.OnSample(Change, Sec(1));
        machine.OnSample(Change, Sec(2)); // Busy 진입 (마지막 변화 t=2)
        machine.OnSample(Quiet, Sec(3));
        machine.OnSample(Quiet, Sec(4));
        machine.OnSample(Quiet, Sec(5));
        Assert.Equal(0, settled);

        machine.OnSample(Quiet, Sec(6)); // 정지 4초 → Settled

        Assert.Equal(1, settled);
        Assert.Equal(AlertState.Settled, stateInCallback);
        Assert.Equal(AlertState.Idle, machine.State);

        // 이후 계속 정지해도 추가 이벤트는 없다.
        machine.OnSample(Quiet, Sec(7));
        machine.OnSample(Quiet, Sec(8));
        Assert.Equal(1, settled);
        Assert.Equal(AlertState.Idle, machine.State);
    }

    // ⑥ Busy 도중 재변화 → 정지 타이머 리셋
    [Fact]
    public void ChangeDuringBusy_ResetsSettleTimer()
    {
        var machine = CreateSettled();
        int settled = 0;
        machine.Settled += () => settled++;

        machine.OnSample(Quiet, Sec(0));
        machine.OnSample(Change, Sec(1));
        machine.OnSample(Change, Sec(2)); // Busy 진입
        machine.OnSample(Quiet, Sec(3));
        machine.OnSample(Quiet, Sec(4));
        machine.OnSample(Change, Sec(5)); // 재변화 → 정지 타이머 리셋 (마지막 변화 t=5)
        machine.OnSample(Quiet, Sec(6)); // 리셋 전 기준이면 원래 Settled였을 시점
        machine.OnSample(Quiet, Sec(7));
        machine.OnSample(Quiet, Sec(8)); // 정지 3초

        Assert.Equal(AlertState.Busy, machine.State);
        Assert.Equal(0, settled);

        machine.OnSample(Quiet, Sec(9)); // 정지 4초
        Assert.Equal(1, settled);
        Assert.Equal(AlertState.Idle, machine.State);
    }

    // ⑦ 타임스탬프 역행·중복 안전
    [Fact]
    public void BackwardOrDuplicateTimestamps_DoNotSettleEarly()
    {
        var machine = CreateSettled();
        int settled = 0;
        machine.Settled += () => settled++;

        machine.OnSample(Quiet, Sec(0));
        machine.OnSample(Change, Sec(1));
        machine.OnSample(Change, Sec(2)); // Busy 진입, 마지막 변화 t=2
        machine.OnSample(Quiet, Sec(3));  // 정지 1초
        Assert.Equal(AlertState.Busy, machine.State);

        machine.OnSample(Quiet, Sec(3));  // 같은 타임스탬프 중복 → 시간 진행 없음
        machine.OnSample(Quiet, Sec(1));  // 역행 → 시간 진행 없음
        Assert.Equal(AlertState.Busy, machine.State);
        Assert.Equal(0, settled);

        machine.OnSample(Quiet, Sec(5));  // 정지 3초
        Assert.Equal(AlertState.Busy, machine.State);

        machine.OnSample(Quiet, Sec(6));  // 정지 4초
        Assert.Equal(1, settled);

        // Busy 중 중복 타임스탬프로 재변화가 와도 예외 없이 동작한다.
        machine.OnSample(Change, Sec(7));
        machine.OnSample(Change, Sec(7));
        Assert.Equal(AlertState.Busy, machine.State);
    }

    // ⑧ Changed 모드 펄스 + 쿨다운
    [Fact]
    public void ChangedMode_PulsesOnceOnStreakAndRespectsCooldown()
    {
        var machine = CreateChanged(changedSamples: 2, cooldownSeconds: 4);
        int changed = 0;
        int settled = 0;
        machine.Changed += () => changed++;
        machine.Settled += () => settled++;

        machine.OnSample(Change, Sec(0)); // 기준
        machine.OnSample(Change, Sec(1)); // 1회 연속 → 아직
        Assert.Equal(0, changed);

        machine.OnSample(Change, Sec(2)); // 2회 연속 → 펄스 1회 (쿨다운 t=6까지)
        Assert.Equal(1, changed);
        Assert.Equal(AlertState.Idle, machine.State);

        machine.OnSample(Change, Sec(3)); // 같은 변화 구간 → 추가 펄스 없음
        Assert.Equal(1, changed);

        machine.OnSample(Quiet, Sec(4));  // 변화 끊김
        machine.OnSample(Change, Sec(4.5));
        machine.OnSample(Change, Sec(5)); // 2회 연속이지만 쿨다운 중
        Assert.Equal(1, changed);

        machine.OnSample(Change, Sec(6)); // 쿨다운 종료 → 펄스
        Assert.Equal(2, changed);
        Assert.Equal(0, settled);
    }

    // Changed 모드: 1회 설정이면 첫 변화에 바로 알린다.
    [Fact]
    public void ChangedMode_WithSingleSample_PulsesImmediately()
    {
        var machine = CreateChanged(changedSamples: 1, cooldownSeconds: 4);
        int changed = 0;
        machine.Changed += () => changed++;

        machine.OnSample(Quiet, Sec(0));  // 기준
        machine.OnSample(Quiet, Sec(1));
        Assert.Equal(0, changed);

        machine.OnSample(Change, Sec(2));
        Assert.Equal(1, changed);
        Assert.Equal(AlertState.Idle, machine.State);
    }

    // Changed 모드에서도 변화가 임계치 미만이면 펄스가 없다.
    [Fact]
    public void ChangedMode_BelowThreshold_DoesNotPulse()
    {
        var machine = CreateChanged(changedSamples: 2);
        int changed = 0;
        machine.Changed += () => changed++;

        for (int i = 0; i < 10; i++)
            machine.OnSample(Quiet, Sec(i));

        Assert.Equal(0, changed);
    }

    // 설정값: BusySamples=1, SettleDuration=3초
    [Fact]
    public void CustomOptions_ControlBusyAndSettleTiming()
    {
        var machine = CreateSettled(busySamples: 1, settleSeconds: 3, minBeforeBusySeconds: 0);
        int settled = 0;
        machine.Settled += () => settled++;

        machine.OnSample(Quiet, Sec(0));
        machine.OnSample(Change, Sec(1)); // 1회 변화로 바로 Busy
        Assert.Equal(AlertState.Busy, machine.State);

        machine.OnSample(Quiet, Sec(3));  // 정지 2초
        Assert.Equal(0, settled);

        machine.OnSample(Quiet, Sec(4));  // 정지 3초
        Assert.Equal(1, settled);
    }

    // 설정값: MinBeforeBusy보다 Busy에 머문 시간이 짧으면 일찍 Settled하지 않는다.
    [Fact]
    public void MinBeforeBusy_DelaysSettled()
    {
        var machine = CreateSettled(busySamples: 2, settleSeconds: 0.5, minBeforeBusySeconds: 2);
        int settled = 0;
        machine.Settled += () => settled++;

        machine.OnSample(Quiet, Sec(0));
        machine.OnSample(Change, Sec(1));
        machine.OnSample(Change, Sec(2));   // Busy 진입 (t=2)
        machine.OnSample(Quiet, Sec(2.5));  // 정지 0.5초지만 Busy 0.5초
        Assert.Equal(0, settled);
        machine.OnSample(Quiet, Sec(3.5));  // Busy 1.5초
        Assert.Equal(0, settled);
        machine.OnSample(Quiet, Sec(4.5));  // Busy 2.5초 → Settled
        Assert.Equal(1, settled);
    }

    // 임계치 경계: BusyThreshold 이상이면 변화로 본다.
    [Fact]
    public void ThresholdBoundary_IsInclusive()
    {
        var machine = CreateSettled(threshold: 0.01, busySamples: 2, settleSeconds: 4);
        machine.OnSample(Quiet, Sec(0));
        machine.OnSample(0.009, Sec(1));
        machine.OnSample(0.009, Sec(2));
        Assert.Equal(AlertState.Idle, machine.State);

        machine.OnSample(0.01, Sec(3));
        machine.OnSample(0.01, Sec(4));
        Assert.Equal(AlertState.Busy, machine.State);
    }

    // Reset: 상태와 기준 프레임을 비우고, 다음 샘플은 다시 기준이 된다.
    [Fact]
    public void Reset_ClearsStateAndBaseline()
    {
        var machine = CreateSettled();
        int settled = 0;
        machine.Settled += () => settled++;

        machine.OnSample(Quiet, Sec(0));
        machine.OnSample(Change, Sec(1));
        machine.OnSample(Change, Sec(2));
        Assert.Equal(AlertState.Busy, machine.State);

        machine.Reset();
        Assert.Equal(AlertState.Idle, machine.State);

        // Reset 직후 첫 샘플은 기준 프레임(변화 없음)으로 처리된다.
        machine.OnSample(Change, Sec(3));
        Assert.Equal(AlertState.Idle, machine.State);
        machine.OnSample(Quiet, Sec(4));
        machine.OnSample(Quiet, Sec(5));
        Assert.Equal(AlertState.Idle, machine.State);
        Assert.Equal(0, settled);

        // 다시 2회 연속 변화 → Busy, 4초 정지 → Settled.
        machine.OnSample(Change, Sec(6));
        machine.OnSample(Change, Sec(7));
        Assert.Equal(AlertState.Busy, machine.State);
        machine.OnSample(Quiet, Sec(11)); // 11-7 = 4초
        Assert.Equal(1, settled);
    }

    // TimeSpan 오버로드도 같은 값으로 동작한다.
    [Fact]
    public void TimeSpanOverload_MatchesTicksOverload()
    {
        var machine = CreateSettled();
        int settled = 0;
        machine.Settled += () => settled++;

        machine.OnSample(Quiet, TimeSpan.FromSeconds(0));
        machine.OnSample(Change, TimeSpan.FromSeconds(1));
        machine.OnSample(Change, TimeSpan.FromSeconds(2));
        machine.OnSample(Quiet, TimeSpan.FromSeconds(6));

        Assert.Equal(1, settled);
    }

    // NaN은 변화 없음으로 처리한다.
    [Fact]
    public void NaNRatio_IsTreatedAsNoChange()
    {
        var machine = CreateSettled(busySamples: 2);
        machine.OnSample(Quiet, Sec(0));
        machine.OnSample(double.NaN, Sec(1));
        machine.OnSample(double.NaN, Sec(2));

        Assert.Equal(AlertState.Idle, machine.State);
    }

    // 잘못된 설정값은 생성자에서 거부한다.
    [Theory]
    [InlineData(-0.1, 2, 4)]
    [InlineData(1.5, 2, 4)]
    [InlineData(0.005, 0, 4)]
    [InlineData(0.005, 2, -1)]
    public void InvalidOptions_Throw(double threshold, int busySamples, double settleSeconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AlertStateMachine(new AlertStateMachineOptions
        {
            BusyThreshold = threshold,
            BusySamples = busySamples,
            SettleDuration = TimeSpan.FromSeconds(settleSeconds),
        }));
    }

    private static AlertStateMachine CreateFromSensitivity(AlertSensitivity sensitivity, AlertMode mode = AlertMode.Settled)
    {
        AlertSensitivityPreset preset = AlertSensitivityPresets.Get(sensitivity);
        return new AlertStateMachine(new AlertStateMachineOptions
        {
            Mode = mode,
            BusyThreshold = preset.BusyThreshold,
            BusySamples = preset.BusySamples,
            ChangedSamples = preset.ChangedSamples,
        });
    }

    // 기본 감도(보통, 2.5%)에서는 0.5% 미세 변화를 변화로 보지 않아 Busy에 들어가지 않는다.
    [Fact]
    public void NormalSensitivity_IgnoresTinyHalfPercentChanges()
    {
        var machine = CreateFromSensitivity(AlertSensitivity.Normal);
        int settled = 0;
        machine.Settled += () => settled++;

        machine.OnSample(Quiet, Sec(0)); // 기준
        for (int i = 1; i <= 10; i++)
            machine.OnSample(0.005, Sec(i)); // 0.5% 변화가 계속돼도 기본 감도에서는 무변화

        Assert.Equal(AlertState.Idle, machine.State);
        Assert.Equal(0, settled);

        // 2.5% 이상 변화가 3회 연속이면 Busy에 들어간다.
        machine.OnSample(0.025, Sec(11));
        machine.OnSample(0.025, Sec(12));
        Assert.Equal(AlertState.Idle, machine.State);
        machine.OnSample(0.025, Sec(13));
        Assert.Equal(AlertState.Busy, machine.State);
    }

    // 민감(0.8%)은 1% 변화가 2회 연속이면 Busy, 더 작은 0.5%는 무시한다.
    [Fact]
    public void HighSensitivity_EntersBusyOnOnePercentChangesAfterTwoSamples()
    {
        var machine = CreateFromSensitivity(AlertSensitivity.High);
        machine.OnSample(Quiet, Sec(0));
        machine.OnSample(0.005, Sec(1));
        machine.OnSample(0.005, Sec(2));
        Assert.Equal(AlertState.Idle, machine.State);

        machine.OnSample(0.01, Sec(3));
        Assert.Equal(AlertState.Idle, machine.State);
        machine.OnSample(0.01, Sec(4));
        Assert.Equal(AlertState.Busy, machine.State);
    }

    // 둔감(5%)은 2.5% 변화를 무시하고 5% 변화가 3회 연속이면 Busy에 들어간다.
    [Fact]
    public void LowSensitivity_IgnoresHalfNormalChangesAndNeedsThreeSamples()
    {
        var machine = CreateFromSensitivity(AlertSensitivity.Low);
        machine.OnSample(Quiet, Sec(0));
        for (int i = 1; i <= 5; i++)
            machine.OnSample(0.025, Sec(i));
        Assert.Equal(AlertState.Idle, machine.State);

        machine.OnSample(0.05, Sec(6));
        machine.OnSample(0.05, Sec(7));
        Assert.Equal(AlertState.Idle, machine.State);
        machine.OnSample(0.05, Sec(8));
        Assert.Equal(AlertState.Busy, machine.State);
    }

    // Changed 모드에서도 기본 감도(보통)는 0.5% 변화에 알리지 않는다.
    [Fact]
    public void NormalSensitivity_ChangedMode_IgnoresHalfPercentChanges()
    {
        var machine = CreateFromSensitivity(AlertSensitivity.Normal, AlertMode.Changed);
        int changed = 0;
        machine.Changed += () => changed++;

        machine.OnSample(Quiet, Sec(0));
        for (int i = 1; i <= 10; i++)
            machine.OnSample(0.005, Sec(i));

        Assert.Equal(0, changed);
    }

    // 옵션 기본값은 기본 감도(보통) 프리셋과 같다.
    [Fact]
    public void DefaultOptions_MatchNormalPreset()
    {
        var options = new AlertStateMachineOptions();
        AlertSensitivityPreset normal = AlertSensitivityPresets.Get(AlertSensitivity.Normal);

        Assert.Equal(normal.BusyThreshold, options.BusyThreshold, 9);
        Assert.Equal(normal.BusySamples, options.BusySamples);
        Assert.Equal(normal.ChangedSamples, options.ChangedSamples);
    }
}
