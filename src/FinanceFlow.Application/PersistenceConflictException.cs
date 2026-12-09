namespace FinanceFlow.Application;

/// <summary>
/// Which database rule rejected a write.
/// </summary>
public enum PersistenceConflict
{
    /// <summary>Another category already has the same name, ignoring letter casing (unique index).</summary>
    DuplicateCategoryName,

    /// <summary>The category is still referenced by transactions (restrictive foreign key).</summary>
    CategoryInUse,

    /// <summary>The referenced category no longer exists (foreign key).</summary>
    CategoryNotFound,

    /// <summary>The row being updated no longer exists: it was deleted after it was loaded.</summary>
    RecordNotFound,
}

/// <summary>
/// Thrown by repositories when the database rejects a write because of a constraint.
/// </summary>
/// <remarks>
/// Use cases check these rules before writing, to return a clear error. Two concurrent requests can both
/// pass that check, though; the database constraint is the final guard, and this exception lets the use
/// case report the same error instead of a server failure.
/// </remarks>
public sealed class PersistenceConflictException : Exception
{
    public PersistenceConflictException(PersistenceConflict conflict, Exception? innerException = null)
        : base($"The database rejected the write: {conflict}.", innerException)
    {
        Conflict = conflict;
    }

    public PersistenceConflictException()
        : this(PersistenceConflict.DuplicateCategoryName)
    {
    }

    public PersistenceConflictException(string message)
        : base(message)
    {
    }

    public PersistenceConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public PersistenceConflict Conflict { get; }
}
