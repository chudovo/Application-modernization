using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Purchasing.Web.Infrastructure;

/// <summary>
/// Reads an amount the way the old page's RangeValidator with Type="Currency" did under de-DE: digits, optionally
/// in groups of three separated by points, optionally a comma and up to two decimals. Nothing else. The built-in
/// binder is more generous: it takes the point in "750.50" for a thousands separator and returns 75050.
/// </summary>
public partial class GermanAmountModelBinder : IModelBinder
{
    [GeneratedRegex(@"^\s*([-+])?((\d{1,3}(\.\d{3})+)|\d*),?(\d{0,2})\s*$")]
    private static partial Regex Amount();

    public Task BindModelAsync(ModelBindingContext context)
    {
        var value = context.ValueProvider.GetValue(context.ModelName);
        if (value == ValueProviderResult.None) return Task.CompletedTask;
        context.ModelState.SetModelValue(context.ModelName, value);

        var text = value.FirstValue;
        if (string.IsNullOrWhiteSpace(text))
        {
            context.Result = ModelBindingResult.Success(null);
            return Task.CompletedTask;
        }

        if (Amount().IsMatch(text)
            && decimal.TryParse(text.Replace(".", "").Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
        {
            context.Result = ModelBindingResult.Success(amount);
        }
        else
        {
            var message = context.ModelMetadata.ValidatorMetadata.OfType<System.ComponentModel.DataAnnotations.RangeAttribute>()
                .FirstOrDefault()?.ErrorMessage ?? "Der Betrag ist ungültig.";
            context.ModelState.TryAddModelError(context.ModelName, message);
            context.Result = ModelBindingResult.Failed();
        }
        return Task.CompletedTask;
    }
}
