namespace JobPilot;

public class JobPilotException : Exception
{
    public JobPilotException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

/// <summary>The job, run, user, role or other item doesn't exist (or the caller may not know it exists).</summary>
public sealed class NotFoundException : JobPilotException
{
    public NotFoundException(string message) : base(message)
    {
    }
}

/// <summary>The caller is signed in but not allowed to do this.</summary>
public sealed class ForbiddenException : JobPilotException
{
    public ForbiddenException(string message = "You don't have permission to do that.") : base(message)
    {
    }
}

/// <summary>The request is invalid: bad cron, unknown function, malformed JSON and so on.</summary>
public sealed class JobPilotValidationException : JobPilotException
{
    public JobPilotValidationException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

/// <summary>The provider doesn't support this feature.</summary>
public sealed class NotSupportedByProviderException : JobPilotException
{
    public NotSupportedByProviderException(string feature) : base($"This scheduler doesn't support {feature}.")
    {
    }
}
