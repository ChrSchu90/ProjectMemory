namespace ProjectMemory.Tools;

/// <summary>
/// Describes an exceeded server-side budget using only fixed diagnostic values.
/// </summary>
/// <param name="Reason">The stable machine-readable budget identifier.</param>
/// <param name="Limit">The applied maximum value for the budget.</param>
/// <param name="Unit">The unit in which the limit is measured.</param>
internal sealed record ErrorDetails(ErrorReason Reason, long Limit, ErrorUnit Unit);
