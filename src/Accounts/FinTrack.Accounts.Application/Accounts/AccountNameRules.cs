using FinTrack.Accounts.Domain.Accounts;
using FluentValidation;

namespace FinTrack.Accounts.Application.Accounts;

/// <summary>
/// The shape of an account name, as validation rules (a copy of Budget's bucket-name rules, plan 2 C2: the same codes, so the answers do
/// not change with the move). Each failure becomes <c>validation.failed</c> with <c>field</c> = <c>name</c> and one of these <c>rule</c>s:
/// <c>NotEmptyValidator</c>, <c>MaximumLengthValidator</c>, <see cref="NoSurroundingWhiteSpace"/>, <see cref="NoControlCharacters"/>. A
/// name is never trimmed or corrected: the client sends it clean.
/// </summary>
public static class AccountNameRules
{
    /// <summary>The rule code for a name, note or tag starting or ending with white space.</summary>
    public const string NoSurroundingWhiteSpace = "NoSurroundingWhiteSpace";

    /// <summary>The rule code for a name, note or tag with a control character (a tab, a line break where none is allowed).</summary>
    public const string NoControlCharacters = "NoControlCharacters";

    /// <summary>Adds the name rules to <paramref name="rule"/>.</summary>
    public static IRuleBuilderOptions<T, string> AccountName<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty()
            .MaximumLength(Account.MaxNameLength)
            .Must(name => name is null || name.Length == 0 || (!char.IsWhiteSpace(name[0]) && !char.IsWhiteSpace(name[^1])))
            .WithErrorCode(NoSurroundingWhiteSpace)
            .Must(name => name is null || !name.Any(char.IsControl))
            .WithErrorCode(NoControlCharacters);
}
