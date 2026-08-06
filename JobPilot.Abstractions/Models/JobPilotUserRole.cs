namespace JobPilot.Abstractions.Models;

public enum JobPilotUserRole
{
    Viewer = 0,
    Operator = 1,
    Manager = 2,
    Admin = 3
}

public enum JobPilotAction
{
    View = 0,
    Trigger = 1,
    PauseToggle = 2,
    CancelStop = 3,
    CreateEdit = 4,
    Delete = 5,
    ControlHost = 6
}
