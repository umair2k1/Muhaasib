namespace Muhaasib.Provisioning;

public record ProvisionRequest(
    string Name,
    string Subdomain,
    string OwnerEmail,
    string OwnerName,
    string BranchCode = "B01",
    string BranchName = "Main Branch",
    string? Gstin = null,
    string Timezone = "Asia/Kolkata",
    string? OwnerPassword = null
);
