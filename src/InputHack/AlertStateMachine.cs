namespace InputHack;

/// <summary>판정기 상태.</summary>
public enum AlertState
{
    /// <summary>변화를 기다리는 평소 상태.</summary>
    Idle,

    /// <summary>변화가 이어지고 있어 응답을 기다리는 상태.</summary>
    Busy,

    /// <summary>변화가 멈춰 알림을 낸 순간의 상태. 이벤트가 끝나면 Idle로 돌아간다.</summary>
    Settled,
}

/// <summary>알림 방식.</summary>
public enum AlertMode
{
    /// <summary>변화가 멈추면(정지하면) 알린다. 기본값.</summary>
    Settled,

    /// <summary>변화가 감지되면 알린다(반전 옵션).</summary>
    Changed,
}

/// <summary>판정기 설정값. 생성자에 넘겨 임계치·샘플 수·정지 시간을 조절한다.</summary>
public sealed class AlertStateMachineOptions
{
    /// <summary>변화로 볼 최소 changeRatio(0~1). 기본 0.025(2.5%, 감도 보통 프리셋).</summary>
    public double BusyThreshold { get; init; } = 0.025;

    /// <summary>연속으로 변화가 감지돼야 Busy로 보는 샘플 수. 기본 3(감도 보통 프리셋).</summary>
    public int BusySamples { get; init; } = 3;

    /// <summary>마지막 변화 뒤 이만큼 무변화가 이어지면 Settled로 본다. 기본 4초(3~5초 범위 권장).</summary>
    public TimeSpan SettleDuration { get; init; } = TimeSpan.FromSeconds(4);

    /// <summary>Busy에 들어간 뒤 최소 이만큼 지나야 Settled를 낼 수 있다. 기본 1초.</summary>
    public TimeSpan MinBeforeBusy { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>알림 방식. 기본 Settled(정지 시 알림).</summary>
    public AlertMode Mode { get; init; } = AlertMode.Settled;

    /// <summary>Changed 모드에서 알림을 낼 연속 변화 샘플 수. 기본 2. 1이면 첫 변화에 바로 알린다.</summary>
    public int ChangedSamples { get; init; } = 2;

    /// <summary>Changed 모드에서 알림을 낸 뒤 다시 알리지 않는 쿨다운. 기본 4초.</summary>
    public TimeSpan ChangedCooldown { get; init; } = TimeSpan.FromSeconds(4);
}

/// <summary>
/// 영역의 변화율(changeRatio)만 보고 "변화 중(Busy) → 정지(Settled)"를 판정하는 순수 상태 머신.
/// UI·Win32·캡처 타입을 참조하지 않으며, 시간은 외부에서 받은 타임스탬프만 사용한다.
/// 스레드 안전하지 않으므로 한 스레드에서만 호출한다.
/// </summary>
public sealed class AlertStateMachine
{
    private readonly AlertStateMachineOptions _options;

    private AlertState _state = AlertState.Idle;
    private bool _hasBaseline;
    private long _lastTimestampTicks;
    private long _lastChangeTicks;
    private long _busySinceTicks;
    private int _changeStreak;
    private bool _pulseSent;
    private long _cooldownUntilTicks;

    /// <summary>기본 설정값으로 판정기를 만든다.</summary>
    public AlertStateMachine()
        : this(null)
    {
    }

    /// <summary>지정한 설정값으로 판정기를 만든다. null이면 기본 설정값을 쓴다.</summary>
    public AlertStateMachine(AlertStateMachineOptions? options)
    {
        _options = options ?? new AlertStateMachineOptions();
        Validate(_options);
    }

    /// <summary>이 판정기가 쓰는 설정값.</summary>
    public AlertStateMachineOptions Options => _options;

    /// <summary>현재 상태. 기본은 <see cref="AlertState.Idle"/>.</summary>
    public AlertState State => _state;

    /// <summary>변화가 멈춰 정지로 판정될 때 한 번 발생한다(Settled 모드).</summary>
    public event Action? Settled;

    /// <summary>변화가 감지돼 알림을 낼 때 한 번 발생한다(Changed 모드).</summary>
    public event Action? Changed;

    /// <summary>
    /// 고정 주기 샘플 하나를 넣는다. 첫 호출은 기준 프레임으로만 쓰고 변화 없음으로 처리한다.
    /// </summary>
    /// <param name="changeRatio">ROI 픽셀 중 바뀐 픽셀 비율(0~1).</param>
    /// <param name="timestampTicks">샘플 시각(<see cref="TimeSpan.Ticks"/> 단위, 100ns). 뒤로 가거나 같은 값이면 시간이 흐르지 않은 것으로 본다.</param>
    public void OnSample(double changeRatio, long timestampTicks)
    {
        if (!_hasBaseline)
        {
            _hasBaseline = true;
            _lastTimestampTicks = timestampTicks;
            return;
        }

        // 타임스탬프가 역행·중복되면 시간을 진행시키지 않는다.
        long now = timestampTicks < _lastTimestampTicks ? _lastTimestampTicks : timestampTicks;
        _lastTimestampTicks = now;

        bool isChange = !double.IsNaN(changeRatio) && changeRatio >= _options.BusyThreshold;

        if (_options.Mode == AlertMode.Changed)
            ProcessChangedMode(now, isChange);
        else
            ProcessSettledMode(now, isChange);
    }

    /// <summary><see cref="TimeSpan"/>으로 샘플 시각을 넘기는 편의 오버로드.</summary>
    public void OnSample(double changeRatio, TimeSpan timestamp)
        => OnSample(changeRatio, timestamp.Ticks);

    /// <summary>
    /// 판정 상태를 모두 비운다. 사용자가 해당 탭을 다시 보거나 창 크기·ROI가 바뀌었을 때 호출한다.
    /// 다음 샘플은 다시 기준 프레임(변화 없음)으로 취급된다.
    /// </summary>
    public void Reset()
    {
        _state = AlertState.Idle;
        _hasBaseline = false;
        _lastTimestampTicks = 0;
        _lastChangeTicks = 0;
        _busySinceTicks = 0;
        _changeStreak = 0;
        _pulseSent = false;
        _cooldownUntilTicks = 0;
    }

    private void ProcessSettledMode(long now, bool isChange)
    {
        if (_state == AlertState.Idle)
        {
            if (!isChange)
            {
                _changeStreak = 0;
                return;
            }

            _changeStreak++;
            if (_changeStreak >= _options.BusySamples)
            {
                _state = AlertState.Busy;
                _busySinceTicks = now;
                _lastChangeTicks = now;
                _changeStreak = 0;
            }
            return;
        }

        // Busy: 변화가 이어지면 정지 타이머를 리셋한다.
        if (isChange)
        {
            _lastChangeTicks = now;
            return;
        }

        long quietTicks = now - _lastChangeTicks;
        long busyTicks = now - _busySinceTicks;
        if (quietTicks < _options.SettleDuration.Ticks || busyTicks < _options.MinBeforeBusy.Ticks)
            return;

        _state = AlertState.Settled;
        try
        {
            Settled?.Invoke();
        }
        finally
        {
            // 알림 직후 Idle로 복귀한다(콜백 안에서 Reset을 불러도 결과는 같다).
            _state = AlertState.Idle;
            _changeStreak = 0;
        }
    }

    private void ProcessChangedMode(long now, bool isChange)
    {
        if (!isChange)
        {
            _changeStreak = 0;
            _pulseSent = false;
            return;
        }

        if (_changeStreak < int.MaxValue)
            _changeStreak++;

        // 같은 변화 구간에서는 한 번만, 쿨다운 중에는 알리지 않는다.
        if (_pulseSent || _changeStreak < _options.ChangedSamples || now < _cooldownUntilTicks)
            return;

        _pulseSent = true;
        _cooldownUntilTicks = now + _options.ChangedCooldown.Ticks;
        Changed?.Invoke();
    }

    private static void Validate(AlertStateMachineOptions options)
    {
        if (double.IsNaN(options.BusyThreshold) || options.BusyThreshold < 0 || options.BusyThreshold > 1)
            throw new ArgumentOutOfRangeException(nameof(options), "BusyThreshold는 0~1 범위여야 합니다.");
        if (options.BusySamples < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "BusySamples는 1 이상이어야 합니다.");
        if (options.SettleDuration < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options), "SettleDuration은 0 이상이어야 합니다.");
        if (options.MinBeforeBusy < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options), "MinBeforeBusy는 0 이상이어야 합니다.");
        if (options.ChangedSamples < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "ChangedSamples는 1 이상이어야 합니다.");
        if (options.ChangedCooldown < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options), "ChangedCooldown은 0 이상이어야 합니다.");
    }
}
