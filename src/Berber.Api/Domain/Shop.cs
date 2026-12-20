namespace Berber.Api.Domain;

/// <summary>Shop-wide settings. The table always holds exactly one row (Id = 1).</summary>
public class ShopSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public required string Name { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }

    /// <summary>IANA time zone of the shop, e.g. "Europe/Istanbul". Working hours are in this zone.</summary>
    public string TimeZoneId { get; set; } = "Europe/Istanbul";

    /// <summary>Customers can no longer cancel or reschedule by link this many hours before the start.</summary>
    public int CancellationCutoffHours { get; set; } = 2;

    /// <summary>How many days ahead customers can book.</summary>
    public int BookingHorizonDays { get; set; } = 30;

    /// <summary>Earliest bookable slot is at least this many minutes from now.</summary>
    public int MinLeadMinutes { get; set; } = 30;

    /// <summary>Customer data on past appointments is anonymized after this many months.</summary>
    public int RetentionMonths { get; set; } = 12;
}

/// <summary>A day the whole shop is closed (in the shop's time zone).</summary>
public class ShopHoliday
{
    public DateOnly Date { get; set; }
    public string? Name { get; set; }
}
