namespace FinTrack.Budget.Contracts.V1.Accounts;

/// <summary>
/// Body of <c>POST /api/v1/accounts/{id}/rename</c>. Answers 204; renaming to the current name changes nothing. Fails with
/// <c>account.not_found</c> (404), <c>account.archived</c> or <c>account.name_taken</c> (422).
/// </summary>
/// <param name="Name">The new name, with the rules of <see cref="CreateAccountRequest.Name"/>.</param>
public sealed record RenameAccountRequest(string Name);
