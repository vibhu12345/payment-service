using Payments.Application.Exceptions;
using Payments.Domain.Payments;

namespace Payments.Application.Payments;

/// <summary>Checks the request shape before any work is done. Business rules stay in the handler and domain.</summary>
internal static class ProcessPaymentValidator
{
    public static void ThrowIfInvalid(ProcessPaymentCommand command)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(command.RequestId))
            errors["Idempotency-Key"] = ["The Idempotency-Key header is required."];
        else if (command.RequestId.Length > Payment.MaxRequestIdLength)
            errors["Idempotency-Key"] = [$"The Idempotency-Key must be at most {Payment.MaxRequestIdLength} characters."];

        if (string.IsNullOrWhiteSpace(command.CustomerId))
            errors[nameof(command.CustomerId)] = ["Customer ID is required."];
        else if (command.CustomerId.Length > Payment.MaxCustomerIdLength)
            errors[nameof(command.CustomerId)] = [$"Customer ID must be at most {Payment.MaxCustomerIdLength} characters."];

        if (command.Amount <= 0)
            errors[nameof(command.Amount)] = ["Amount must be greater than zero."];
        else if (decimal.Round(command.Amount, 2) != command.Amount)
            errors[nameof(command.Amount)] = ["Amount can have at most two decimal places."];

        if (string.IsNullOrWhiteSpace(command.Currency) || command.Currency.Length != 3 || !command.Currency.All(char.IsLetter))
            errors[nameof(command.Currency)] = ["Currency must be a three-letter ISO code, such as INR."];

        if (errors.Count > 0)
            throw new RequestValidationException(errors);
    }
}
