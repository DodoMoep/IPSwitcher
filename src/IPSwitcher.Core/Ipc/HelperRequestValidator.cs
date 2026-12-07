using IPSwitcher.Core.Models;
using IPSwitcher.Core.Validation;

namespace IPSwitcher.Core.Ipc;

/// <summary>The helper does not trust the app; every request passes through here before anything else happens.</summary>
public static class HelperRequestValidator
{
    /// <returns>A description of the first problem, or null if the request is valid.</returns>
    public static string? GetError(HelperRequest request)
    {
        if (request.InterfaceGuid == Guid.Empty)
        {
            return "The interface GUID is missing.";
        }

        switch (request)
        {
            case ApplyConfigurationRequest { ConfirmationSeconds: < AppSettings.MinConfirmationSeconds or > AppSettings.MaxConfirmationSeconds }:
                return "The confirmation time is invalid.";
            case ApplyConfigurationRequest apply:
                var issue = apply.Target.Validate().FirstOrDefault(i => i.Severity == ValidationSeverity.Error);
                return issue is null ? null : $"{issue.Field}: {issue.Code} '{issue.Value}'";
            case RenameAdapterRequest rename:
                return AdapterNameRules.IsValid(rename.NewName) ? null : "The adapter name is invalid.";
            case SetAdapterStateRequest or RenewDhcpLeaseRequest:
                return null;
            default:
                return "The request type is unknown.";
        }
    }
}
