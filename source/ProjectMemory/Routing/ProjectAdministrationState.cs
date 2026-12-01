namespace ProjectMemory.Routing;

using System;

/// <summary>
/// Contains administrative project inventory data, including durable deletion state.
/// </summary>
/// <param name="MemoryProjectId">The immutable project identifier.</param>
/// <param name="MemoryProjectName">The display name.</param>
/// <param name="Status">The persisted lifecycle status.</param>
/// <param name="DeletionPending">Whether a deletion intent blocks ordinary administration and memory operations.</param>
public sealed record ProjectAdministrationState(Guid MemoryProjectId, string MemoryProjectName, ProjectStatus Status, bool DeletionPending);
