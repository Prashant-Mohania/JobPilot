using System;
using System.Collections.Generic;

namespace JobPilot.Abstractions.Models;

public class JobGroupInfo
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = string.Empty; // e.g. "Finance & Billing", "System Maintenance"
    public string Description { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#3b82f6"; // Badge color
    public List<string> Functions { get; set; } = new(); // Associated function names
    public bool IsCodeDefined { get; set; } // true if auto-registered from [JobGroup] attribute
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
