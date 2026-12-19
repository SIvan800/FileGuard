namespace FileGuard.Core.Models;

/// <summary>
/// The five types of evidence that the risk score weighs. Each corresponds to one source of signals:
/// ChangeRate to FileActivitySignal, and the other four to the detection signals of the same name.
/// Each type has its own weight in the risk score, so several independent types of evidence together reach a higher score than one type alone.
/// </summary>
public enum IndicatorType
{
    ChangeRate,
    EntropyIncrease,
    SuspiciousSuffix,
    RansomNote,
    Canary,
}
