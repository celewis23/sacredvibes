namespace SacredVibes.Domain.Enums;

public enum VisitStatus
{
    NotArrived = 0,
    CheckedIn = 1,
    Completed = 2,
    NoShow = 3
}

public enum CheckoutPaymentStatus
{
    Unpaid = 0,
    Pending = 1,
    Paid = 2,
    PartiallyRefunded = 3,
    Refunded = 4
}

public enum CheckoutLineKind
{
    Service = 0,
    Item = 1,
    Discount = 2
}

public enum PaymentMethod
{
    TapOnPhone = 0,
    TypedCard = 1,
    Cash = 2,
    Other = 3,
    Terminal = 4
}

// Not all "Other" is the same for reporting — matches the mockup's Payments table.
public enum OtherPaymentType
{
    Zelle = 0,
    CashApp = 1,
    Check = 2
}

public enum PaymentAttemptStatus
{
    Created = 0,
    Pending = 1,
    Completed = 2,
    Failed = 3,
    Canceled = 4,
    Unknown = 5
}

public enum RefundStatus
{
    Pending = 0,
    Completed = 1,
    Failed = 2
}
