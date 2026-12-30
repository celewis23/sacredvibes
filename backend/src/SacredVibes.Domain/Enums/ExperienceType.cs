namespace SacredVibes.Domain.Enums;

// Group: recurring/public offerings (weekly classes, community events) that keep the
// existing request-then-approve booking flow. Private: one-on-one sessions (massage,
// personal/couples sound healing) that book and charge instantly, no approval step.
public enum ExperienceType
{
    Group = 0,
    Private = 1
}
