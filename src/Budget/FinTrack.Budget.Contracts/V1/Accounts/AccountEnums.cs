namespace FinTrack.Budget.Contracts.V1.Accounts;

/// <summary>What kind of place an account is. JSON: the member's name. New kinds (exchange, wallet, broker) join as new members.</summary>
public enum AccountKind
{
    /// <summary>A bank account.</summary>
    Bank,

    /// <summary>Cash: a wallet, a box at home.</summary>
    Cash,

    /// <summary>Any other place that holds money in one currency.</summary>
    Other,
}

/// <summary>Whether an account is in use. JSON: the member's name.</summary>
public enum AccountStatus
{
    /// <summary>In use.</summary>
    Active,

    /// <summary>Put away: takes no new balance.</summary>
    Archived,
}
