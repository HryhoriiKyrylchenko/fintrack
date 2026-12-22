namespace FinTrack.Accounts.Domain.Accounts;

/// <summary>
/// What kind of place an account is (ARCHITECTURE 14.2, plan 2 C2). Phase 2 has money in one currency only; <c>Exchange</c>,
/// <c>Wallet</c> and <c>Broker</c> join with Investments as new members. Stored by name: never rename a member.
/// </summary>
public enum AccountKind
{
    /// <summary>A bank account.</summary>
    Bank,

    /// <summary>Cash: a wallet, a box at home.</summary>
    Cash,

    /// <summary>Any other place that holds money in one currency.</summary>
    Other,
}

/// <summary>Whether an account is in use. Stored by name: never rename a member.</summary>
public enum AccountStatus
{
    /// <summary>In use.</summary>
    Active,

    /// <summary>Put away: accepts no new balance and frees its name.</summary>
    Archived,
}

/// <summary>
/// What an account is for (plan 2 C24, ARCHITECTURE 14.2). A spending account holds day-to-day money, so what it holds beyond its buckets
/// is unbudgeted, not a difference. Stored by name, and only <c>Spending</c> is written: a missing element reads as <c>Savings</c>. Never
/// rename a member.
/// </summary>
public enum AccountPurpose
{
    /// <summary>Money kept for the owner's buckets. The default.</summary>
    Savings,

    /// <summary>Day-to-day money.</summary>
    Spending,
}
