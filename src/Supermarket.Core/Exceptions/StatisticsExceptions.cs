namespace Supermarket.Core.Exceptions;

public sealed class StatisticsAuthorizationException : UnauthorizedAccessException
{
    public StatisticsAuthorizationException()
        : base("Chỉ Admin được phép xem thống kê Dashboard.") { }
}

public sealed class StatisticsValidationException : ArgumentException
{
    public StatisticsValidationException(string message, string paramName)
        : base(message, paramName) { }
}
