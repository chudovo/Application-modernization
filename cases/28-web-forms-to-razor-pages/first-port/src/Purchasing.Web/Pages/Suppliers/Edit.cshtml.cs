using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Purchasing.Web.Data;

namespace Purchasing.Web.Pages.Suppliers;

public class EditModel : PageModel
{
    private const string ChangedMeanwhile = "Der Lieferant wurde inzwischen von jemand anderem geändert. Bitte öffnen Sie ihn erneut.";

    // The text boxes and lists of the old page, with its validators as attributes.
    public class InputModel
    {
        public string? Number { get; set; }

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
        public decimal? CreditLimit { get; set; }

        public string? Iban { get; set; }
        public int Version { get; set; }
    }

    [BindProperty] public InputModel Input { get; set; } = new();

    public int Id { get; private set; }
    public bool IsNew { get; private set; }
    public bool Blocked { get; private set; }
    public string Heading { get; private set; } = "";
    public string? Error { get; private set; }
    public string[] Subcategories { get; private set; } = [];
    public string[] Ratings { get; private set; } = [];

    public IActionResult OnGet(int id)
    {
        if (id == 0)
        {
            Input = new InputModel { Number = "(wird vergeben)", CreditLimit = 0, Rating = "B", Category = Catalog.Categories[0] };
            Prepare(null);
            return Page();
        }

        var supplier = Store.Find(id);
        if (supplier == null)
        {
            TempData["Message"] = "Der Lieferant wurde nicht gefunden.";
            return RedirectToPage("Index");
        }
        Input = new InputModel
        {
            Number = supplier.Number, Name = supplier.Name, City = supplier.City, Email = supplier.Email, Phone = supplier.Phone,
            Category = supplier.Category, Subcategory = supplier.Subcategory, PaymentTerms = supplier.PaymentTerms,
            Rating = supplier.Rating, CreditLimit = supplier.CreditLimit, Iban = supplier.Iban, Version = supplier.Version,
        };
        Prepare(supplier);
        return Page();
    }

    // Everything the page shows that is not typed by the user.
    private void Prepare(Supplier? supplier)
    {
        Id = supplier == null ? 0 : supplier.Id;
        IsNew = supplier == null;
        Blocked = supplier != null && supplier.Blocked;
        Heading = supplier == null ? "Neuer Lieferant" : "Lieferant " + supplier.Number;
        Subcategories = Catalog.Subcategories(Input.Category ?? Catalog.Categories[0]);
        Ratings = Catalog.RatingsFor(supplier);
    }

    public IActionResult OnPostCategory(int id)
    {
        Prepare(id == 0 ? null : Store.Find(id));
        return Page();
    }

    public IActionResult OnPostSave(int id)
    {
        Supplier? supplier = id == 0 ? new Supplier() : Store.Find(id);
        if (!ModelState.IsValid)
        {
            Prepare(id == 0 ? null : supplier);
            return Page();
        }
        if (supplier == null || (id != 0 && supplier.Version != Input.Version))
        {
            Prepare(supplier);
            Error = ChangedMeanwhile;
            return Page();
        }

        supplier.Name = (Input.Name ?? "").Trim();
        supplier.City = (Input.City ?? "").Trim();
        supplier.Email = (Input.Email ?? "").Trim();
        supplier.Phone = (Input.Phone ?? "").Trim();
        supplier.Category = Input.Category;
        supplier.Subcategory = Input.Subcategory;
        supplier.PaymentTerms = Input.PaymentTerms;
        supplier.Rating = Input.Rating;
        supplier.CreditLimit = Input.CreditLimit ?? 0;
        supplier.Iban = (Input.Iban ?? "").Trim();

        if (id == 0)
        {
            supplier = Store.Insert(supplier);
            TempData["Message"] = "Lieferant " + supplier.Number + " angelegt.";
        }
        else
        {
            if (!Store.Update(supplier, Input.Version))
            {
                Prepare(supplier);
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
        if (supplier == null) return RedirectToPage("Index");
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
