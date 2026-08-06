using System;

namespace JobPilot.Abstractions.Models;

public enum HostState
{
    Running,
    Stopped,
    Paused,
    Unknown
}

public class HostStatusInfo
{
    public HostState State { get; set; } = HostState.Running;
    public string HostName { get; set; } = string.Empty;
    public int ActiveWorkers { get; set; }
    public DateTime? LastHeartbeat { get; set; }
    public string Message { get; set; } = string.Empty;
}
