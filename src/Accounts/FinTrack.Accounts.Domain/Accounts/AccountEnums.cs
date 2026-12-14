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
