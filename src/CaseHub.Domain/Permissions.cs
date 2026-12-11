namespace CaseHub.Domain;

/// <summary>
/// Permission strings granted to access roles (access_role_permissions.permission).
/// Permissions are granted per location through user_location_roles.
/// </summary>
public static class Permissions
{
    public const string DirectoryView = "directory.view";
    public const string DirectoryEdit = "directory.edit";
    public const string CasesView = "cases.view";
    public const string CasesEdit = "cases.edit";
    public const string CasesClose = "cases.close";
    public const string ArrangementsEdit = "arrangements.edit";
    public const string RequirementsComplete = "requirements.complete";
    public const string RequirementsExempt = "requirements.exempt";
    public const string NotesView = "notes.view";
    public const string NotesEdit = "notes.edit";
    public const string NotesApprove = "notes.approve";
    public const string DocumentsView = "documents.view";
    public const string DocumentsUpload = "documents.upload";
    public const string VolunteersView = "volunteers.view";
    public const string VolunteersEdit = "volunteers.edit";
    public const string ConfigManage = "config.manage";
    public const string UsersManage = "users.manage";
    public const string AuditView = "audit.view";

    public static readonly IReadOnlyList<string> All =
    [
        DirectoryView, DirectoryEdit, CasesView, CasesEdit, CasesClose, ArrangementsEdit,
        RequirementsComplete, RequirementsExempt, NotesView, NotesEdit, NotesApprove,
        DocumentsView, DocumentsUpload, VolunteersView, VolunteersEdit, ConfigManage,
        UsersManage, AuditView
    ];
}
