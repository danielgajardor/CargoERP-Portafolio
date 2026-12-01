using System.Text.Json;
using AtilsonCargoSpa.Services.ShippingLines;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AtilsonCargoSpa.Pages.App.Integraciones;

public sealed record HapagRateRow(
    string Equipment, string ChargeCode, string Description, string Amount, string Currency,
    string Unit, string BaseType, bool Included, bool Chargeable, string Payment);

public sealed record HapagOfferRow(
    string Id, string Product, string Origin, string Destination, string Departure,
    string Arrival, string TransitDays, string ValidTo, string ErrorReason,
    IReadOnlyList<HapagRateRow> Rates, string EquipmentSummary,
    string CancellationFee, string NoShowFee);

public class OffersModel(IShippingOffersProvider offers) : PageModel
{
    [BindProperty] public string Origen { get; set; } = "CLVAP";
    [BindProperty] public string Destino { get; set; } = "DEHAM";
    [BindProperty] public string TipoContenedor { get; set; } = "42GP";
    [BindProperty] public int Cantidad { get; set; } = 1;
    [BindProperty] public int PesoBruto { get; set; } = 10000;
    [BindProperty] public string UnidadPeso { get; set; } = "KG";
    [BindProperty] public DateOnly FechaSalida { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(5);
    [BindProperty] public string CorreoCliente { get; set; } = "";
    [BindProperty] public string ServicioOrigen { get; set; } = "CY";
    [BindProperty] public string ServicioDestino { get; set; } = "CY";
    [BindProperty] public bool QuickQuotes { get; set; } = true;
    [BindProperty] public bool QuickQuotesSpot { get; set; }
    [BindProperty] public bool CargaPeligrosa { get; set; }
    [BindProperty] public string OfferId { get; set; } = "";
    [BindProperty] public string CorreoRecepcion { get; set; } = "";

    public ShippingOffersResult? Resultado { get; private set; }
    public IReadOnlyList<HapagOfferRow> Ofertas { get; private set; } = Array.Empty<HapagOfferRow>();
    public string? CodigoCotizacion { get; private set; }
    public string? ErrorNegocio { get; private set; }
    public bool SolicitudCotizacion { get; private set; }

    public async Task<IActionResult> OnPostPricesAsync(CancellationToken token)
    {
        Resultado = await offers.ConsultarPreciosAsync(new HapagPriceQuery(
            Origen, Destino, TipoContenedor, Cantidad, PesoBruto, UnidadPeso,
            FechaSalida, CorreoCliente, ServicioOrigen, ServicioDestino,
            QuickQuotes, QuickQuotesSpot, CargaPeligrosa), token);

        if (Resultado.Success && !string.IsNullOrWhiteSpace(Resultado.Json))
        {
            using var json = JsonDocument.Parse(Resultado.Json);
            var root = json.RootElement;
            ErrorNegocio = Value(root, "overarchingErrorReason");
            if (root.TryGetProperty("offers", out var offersElement) &&
                offersElement.ValueKind == JsonValueKind.Array)
            {
                Ofertas = offersElement.EnumerateArray()
                    .Where(e => e.ValueKind == JsonValueKind.Object)
                    .Select(ParseOffer)
                    .ToArray();
            }
        }
        return Page();
    }

    public async Task<IActionResult> OnPostQuotationAsync(CancellationToken token)
    {
        SolicitudCotizacion = true;
        // Requiere envío explícito: la API puede crear una cotización real
        // y remitir automáticamente un PDF al destinatario.
        Resultado = await offers.CrearCotizacionAsync(new HapagQuotationQuery(
            OfferId, CorreoCliente, CorreoRecepcion), token);
        if (Resultado.Success && !string.IsNullOrWhiteSpace(Resultado.Json))
        {
            using var json = JsonDocument.Parse(Resultado.Json);
            CodigoCotizacion = Value(json.RootElement, "quotationNumber");
        }
        return Page();
    }

    private static HapagOfferRow ParseOffer(JsonElement o)
    {
        var rates = new List<HapagRateRow>();
        var equipoDescripcion = new List<string>();
        string cancel = "";
        string noShow = "";
        if (o.TryGetProperty("equipments", out var equipment) && equipment.ValueKind == JsonValueKind.Array)
        {
            foreach (var eq in equipment.EnumerateArray())
            {
                if (eq.ValueKind != JsonValueKind.Object) continue;
                string equipmentName = "";
                if (eq.TryGetProperty("requestedEquipment", out var eqRequest))
                    equipmentName = Value(eqRequest, "requestedEquipmentSizeType");
                if (eq.TryGetProperty("requestedEquipment", out var requested))
                {
                    string type = Value(requested, "requestedEquipmentSizeType");
                    string qty = Value(requested, "requestedEquipmentUnits");
                    if (!string.IsNullOrWhiteSpace(type)) equipoDescripcion.Add(qty + " × " + type);
                }
                if (eq.TryGetProperty("rates", out var eqRates) && eqRates.ValueKind == JsonValueKind.Array)
                {
                    foreach (var r in eqRates.EnumerateArray())
                    {
                        if (r.ValueKind != JsonValueKind.Object) continue;
                        rates.Add(new HapagRateRow(
                            equipmentName, Value(r, "chargeTypeCode"),
                            Value(r, "chargeTypeShortDescription"),
                            Value(r, "amount"),
                            Value(r, "currency"),
                            Value(r, "unitOfMeasure"),
                            Value(r, "rateBaseType"),
                            Flag(r, "included"),
                            Flag(r, "chargeable"),
                            Value(r, "pcIndicator")));
                    }
                }
                string cancellation = Value(eq, "cancellationFeeAmount");
                string cancellationCurrency = Value(eq, "cancellationFeeCurrency");
                if (!string.IsNullOrWhiteSpace(cancellation))
                    cancel = cancellation + " " + cancellationCurrency;
                string noShowAmount = Value(eq, "noShowFeeAmount");
                string noShowCurrency = Value(eq, "noShowFeeCurrency");
                if (!string.IsNullOrWhiteSpace(noShowAmount))
                    noShow = noShowAmount + " " + noShowCurrency;
            }
        }

        return new HapagOfferRow(
            Value(o, "carrierOfferRequestReference"),
            Value(o, "productIdentifier"),
            Value(o, "placeOfReceipt"),
            Value(o, "placeOfDelivery"),
            Value(o, "placeOfReceiptDate"),
            Value(o, "placeOfDeliveryDateTime"),
            Value(o, "transitTime"),
            Value(o, "offerValidTo"),
            Value(o, "errorReason"),
            rates, string.Join(", ", equipoDescripcion), cancel, noShow);
    }

    private static bool Flag(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object &&
        obj.TryGetProperty(name, out var val) && val.ValueKind == JsonValueKind.True;

    private static string Value(JsonElement obj, string key)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var value))
            return value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? "" :
                value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.ToString();
        return "";
    }
}
