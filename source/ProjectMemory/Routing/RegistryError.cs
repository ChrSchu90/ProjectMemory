namespace ProjectMemory.Routing;

/// <summary>
/// Describes expected transactional administration failures.
/// </summary>
public enum RegistryError
{
    /// <summary>
    /// There is no explicitly selected project.
    /// </summary>
    ProjectNotFound,

    /// <summary>
    /// The selected project cannot accept bindings.
    /// </summary>
    ProjectArchived,

    /// <summary>
    /// A different or inactive binding already owns the context.
    /// </summary>
    Conflict,

    /// <summary>
    /// A durable deletion intent blocks changes to this project.
    /// </summary>
    ProjectBlocked,

    /// <summary>
    /// The requested project name is already assigned to another project.
    /// </summary>
    AlreadyExists,

    /// <summary>
    /// The exact context has no active binding.
    /// </summary>
    ContextUnbound,

    /// <summary>
    /// The binding belongs to a different project than expected.
    /// </summary>
    ProjectMismatch,

    /// <summary>
    /// Removing the binding would leave no active context.
    /// </summary>
    LastBinding
}
