using System.Numerics;

namespace Xcom.Game;

public sealed class AttackPresentation
{
    public const float PreviewDuration = 0.24f;
    public const float AimDuration = 0.28f;
    public const float FireDuration = 0.12f;
    public const float ResolveDuration = 0.34f;
    public const float RecoverDuration = 0.20f;

    public required AttackPreviewData Preview { get; init; }
    public required bool WillHit { get; init; }
    public required bool WillCrit { get; init; }
    public required int ResolvedDamage { get; init; }
    public required Vector3 MissImpactPoint { get; init; }
    public float Age { get; set; }
    public bool OutcomeApplied { get; set; }
    public bool FinishedRemoval { get; set; }

    public AttackSequencePhase Phase
    {
        get
        {
            if (Age < PreviewDuration)
                return AttackSequencePhase.Preview;
            if (Age < PreviewDuration + AimDuration)
                return AttackSequencePhase.Aim;
            if (Age < PreviewDuration + AimDuration + FireDuration)
                return AttackSequencePhase.Fire;
            if (Age < PreviewDuration + AimDuration + FireDuration + ResolveDuration)
                return AttackSequencePhase.Resolve;
            if (Age < TotalDuration)
                return AttackSequencePhase.Recover;
            return AttackSequencePhase.Complete;
        }
    }

    public float PhaseProgress
    {
        get
        {
            return Phase switch
            {
                AttackSequencePhase.Preview => Age / PreviewDuration,
                AttackSequencePhase.Aim => (Age - PreviewDuration) / AimDuration,
                AttackSequencePhase.Fire => (Age - PreviewDuration - AimDuration) / FireDuration,
                AttackSequencePhase.Resolve => (Age - PreviewDuration - AimDuration - FireDuration) / ResolveDuration,
                AttackSequencePhase.Recover => (Age - PreviewDuration - AimDuration - FireDuration - ResolveDuration) / RecoverDuration,
                _ => 1f,
            };
        }
    }

    public float TotalDuration => PreviewDuration + AimDuration + FireDuration + ResolveDuration + RecoverDuration;
}
