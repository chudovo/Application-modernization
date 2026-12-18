using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Purchasing.Web.Data;
using Purchasing.Web.Infrastructure;

namespace Purchasing.Web.Pages.Suppliers;

public class EditModel : PageModel
{
    private const string ChangedMeanwhile = "Der Lieferant wurde inzwischen von jemand anderem geändert. Bitte öffnen Sie ihn erneut.";

    // What the user may type or choose. The supplier number is not in here.
    public class InputModel
    {
        [Required(ErrorMessage = "Bitte geben Sie den Namen an.")]
        public string? Name { get; set; }

        [Required(ErrorMessage = "Bitte geben Sie den Ort an.")]
        public string? City { get; set; }

        [RegularExpression(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", ErrorMessage = "Die E-Mail-Adresse ist ungültig.")]
        public string? Email { get; set; }

        public string? Phone { get; set; }
        public string? Category { get; set; }
        public string? Subcategory { get; set; }
        public string? PaymentTerms { get; set; }
        public string? Rating { get; set; }

        [Required(ErrorMessage = "Bitte geben Sie das Bestelllimit an.")]
        [Range(typeof(decimal), "0", "100000", ErrorMessage = "Das Bestelllimit muss ein Betrag zwischen 0 und 100.000 sein.")]
        [ModelBinder(typeof(GermanAmountModelBinder))]
        public decimal? CreditLimit { get; set; }

        public string? Iban { get; set; }
        public int Version { get; set; }
    }

    [BindProperty] public InputModel Input { get; set; } = new();

    public bool IsNew { get; private set; }
    public bool Blocked { get; private set; }
    public string Number { get; private set; } = "";
    public string Heading { get; private set; } = "";
    public string? Error { get; private set; }
    public string[] Subcategories { get; private set; } = [];
    public string[] Ratings { get; private set; } = [];

    public IActionResult OnGet(int? id)
    {
        if (id == null)
        {
            Input = new InputModel { CreditLimit = 0, Rating = "B", Category = Catalog.Categories[0] };
            Prepare(null);
            return Page();
        }

        var supplier = Store.Find(id.Value);
        if (supplier == null) return NotFoundToList();
        Input = new InputModel
        {
            Name = supplier.Name, City = supplier.City, Email = supplier.Email, Phone = supplier.Phone,
            Category = supplier.Category, Subcategory = supplier.Subcategory, PaymentTerms = supplier.PaymentTerms,
            Rating = supplier.Rating, CreditLimit = supplier.CreditLimit, Iban = supplier.Iban, Version = supplier.Version,
        };
        Prepare(supplier);
        return Page();
    }

    // Everything the page shows that is not typed by the user.
    private void Prepare(Supplier? supplier)
    {
        IsNew = supplier == null;
        Blocked = supplier != null && supplier.Blocked;
        Number = supplier == null ? "(wird vergeben)" : supplier.Number;
        Heading = supplier == null ? "Neuer Lieferant" : "Lieferant " + supplier.Number;
        Subcategories = Catalog.Subcategories(Input.Category ?? Catalog.Categories[0]);
        Ratings = Catalog.RatingsFor(supplier);
    }

    private IActionResult NotFoundToList()
    {
        TempData["Message"] = "Der Lieferant wurde nicht gefunden.";
        return RedirectToPage("Index");
    }

    /// <summary>
    /// A browser does not send disabled fields. Web Forms did not notice: it took the value of a disabled text box
    /// from view state. Here the rule is written down: limit and bank details of a blocked supplier are not read
    /// from the request at all, whatever it contains. The stored values stay.
    /// </summary>
    private void KeepFrozenFields(Supplier? stored)
    {
        if (stored == null || !stored.Blocked) return;
        Input.CreditLimit = stored.CreditLimit;
        Input.Iban = stored.Iban;
        ModelState.Remove("Input.CreditLimit");
        ModelState.Remove("Input.Iban");
    }

    /// <summary>
    /// Web Forms refused a posted list value that it had not rendered ("event validation"). Nobody had asked for it,
    /// and it was the only thing that enforced who may get rating A. Now each list is checked against what the
    /// page would have offered.
    /// </summary>
    private void CheckChoices(Supplier? stored)
    {
        if (!Catalog.Categories.Contains(Input.Category))
            ModelState.AddModelError("Input.Category", "Die Warengruppe ist unbekannt.");
        else if (!Catalog.Subcategories(Input.Category!).Contains(Input.Subcategory))
            ModelState.AddModelError("Input.Subcategory", "Die Untergruppe gehört nicht zur Warengruppe.");
        if (!Catalog.PaymentTerms.Contains(Input.PaymentTerms))
            ModelState.AddModelError("Input.PaymentTerms", "Das Zahlungsziel ist unbekannt.");
        if (!Catalog.RatingsFor(stored).Contains(Input.Rating))
            ModelState.AddModelError("Input.Rating", "Diese Einstufung ist für den Lieferanten nicht zulässig.");
    }

    // Was AutoPostBack with CausesValidation="false": fill the subgroups, keep what was typed, complain about nothing.
    public IActionResult OnPostCategory(int? id)
    {
        var stored = id == null ? null : Store.Find(id.Value);
        if (id != null && stored == null) return NotFoundToList();
        KeepFrozenFields(stored);
        foreach (var entry in ModelState.Values)
        {
            entry.Errors.Clear();
            entry.ValidationState = ModelValidationState.Skipped;
        }
        ModelState.Remove("Input.Subcategory");
        Input.Subcategory = null;
        Prepare(stored);
        return Page();
    }

    public IActionResult OnPostSave(int? id)
    {
        var stored = id == null ? null : Store.Find(id.Value);
        if (id != null && (stored == null || stored.Version != Input.Version))
        {
            if (stored == null) return NotFoundToList();
            KeepFrozenFields(stored);
            Prepare(stored);
            Error = ChangedMeanwhile;
            return Page();
        }

        KeepFrozenFields(stored);
        CheckChoices(stored);
        if (!ModelState.IsValid)
        {
            Prepare(stored);
            return Page();
        }

        var supplier = stored ?? new Supplier();
        supplier.Name = Input.Name!.Trim();
        supplier.City = Input.City!.Trim();
        supplier.Email = (Input.Email ?? "").Trim();
        supplier.Phone = (Input.Phone ?? "").Trim();
        supplier.Category = Input.Category;
        supplier.Subcategory = Input.Subcategory;
        supplier.PaymentTerms = Input.PaymentTerms;
        supplier.Rating = Input.Rating;
        supplier.CreditLimit = Input.CreditLimit!.Value;
        supplier.Iban = (Input.Iban ?? "").Trim();

        if (stored == null)
        {
            supplier = Store.Insert(supplier);
            TempData["Message"] = "Lieferant " + supplier.Number + " angelegt.";
        }
        else
        {
            if (!Store.Update(supplier, Input.Version))
            {
                Prepare(stored);
                Error = ChangedMeanwhile;
                return Page();
            }
            TempData["Message"] = "Lieferant " + supplier.Number + " gespeichert.";
        }
        return RedirectToPage("Index");
    }

    public IActionResult OnPostBlock(int id)
    {
        var supplier = Store.ToggleBlocked(id);
        if (supplier == null) return NotFoundToList();
        TempData["Message"] = "Lieferant " + supplier.Number + (supplier.Blocked ? " gesperrt." : " entsperrt.");
        return RedirectToPage(new { id });
    }

    public IActionResult OnPostDelete(int id)
    {
        var supplier = Store.Find(id);
        Store.Delete(id);
        if (supplier != null) TempData["Message"] = "Lieferant " + supplier.Number + " gelöscht.";
        return RedirectToPage("Index");
    }
}
