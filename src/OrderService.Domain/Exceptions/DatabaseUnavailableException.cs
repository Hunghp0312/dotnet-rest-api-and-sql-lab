namespace OrderService.Domain.Exceptions;

public sealed class DatabaseUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);
