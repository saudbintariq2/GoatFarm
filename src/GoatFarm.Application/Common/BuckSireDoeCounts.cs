namespace GoatFarm.Application.Common;

/// <summary>Does attributed to a buck by latest open cross (same rules as herd sire filter and breeding).</summary>
public sealed record BuckSireDoeCounts(int WithBuckInPen, int WaitingScan, int ActiveCrossTotal);