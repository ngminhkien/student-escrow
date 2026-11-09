using StudentEscrow.Application.Common;
using StudentEscrow.Application.Orders;

namespace StudentEscrow.Application.Jobs;

// Pure checks for requests and offers, kept apart from the service so they can be tested without a database.
public static class JobRules
{
    public static string Unit(string? unit, JobSettings settings) => unit switch
    {
        null or "" or JobUnits.Days => JobUnits.Days,
        JobUnits.Minutes when settings.AllowMinutes => JobUnits.Minutes,
        _ => throw new ApplicationError("INVALID_DURATION_UNIT", "Thời hạn tính theo ngày.", 400)
    };

    public static void Price(long vnd, string field)
    {
        if (vnd is < JobLimits.MinPriceVnd or > JobLimits.MaxPriceVnd || vnd % JobLimits.PriceStepVnd != 0)
            throw new ApplicationError("INVALID_PRICE",
                $"{field} phải từ 1.000 ₫ đến 10.000.000 ₫ và là bội số của 100 ₫.", 400);
    }

    public static void Duration(int value, string unit, bool review)
    {
        var max = unit == JobUnits.Minutes ? JobLimits.MaxMinutes : review ? JobLimits.MaxReviewDays : JobLimits.MaxDays;
        if (value < 1 || value > max)
            throw new ApplicationError("INVALID_DURATION",
                $"{(review ? "Thời gian nghiệm thu" : "Thời gian giao")} phải từ 1 đến {max} {(unit == JobUnits.Minutes ? "phút" : "ngày")}.", 400);
    }

    // Returns the normalized unit and product type.
    public static (string Unit, string ProductType, string Category) Validate(CreateJobRequest request, JobSettings settings)
    {
        if (string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Description) || string.IsNullOrWhiteSpace(request.AcceptanceCriteria))
            throw new ApplicationError("INVALID_JOB", "Nhập tiêu đề, mô tả và tiêu chí nghiệm thu.", 400);
        var unit = Unit(request.DurationUnit, settings);
        Duration(request.Duration, unit, review: false);
        Duration(request.ReviewDuration, unit, review: true);
        if (request.BudgetVnd is { } budget) Price(budget, "Ngân sách");
        var category = OrderCategories.Normalize(request.Category)!;
        return (unit, ProductTypes.Normalize(request.ProductType), category);
    }

    public static void Validate(SubmitOfferRequest request, string unit)
    {
        Price(request.PriceVnd, "Giá đề xuất");
        Duration(request.Duration, unit, review: false);
    }

    public static bool OverBudget(long priceVnd, long? budgetVnd) => budgetVnd is { } budget && priceVnd > budget;
}
