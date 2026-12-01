using System.Net;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AtilsonCargoSpa.Services.ShippingLines;

public sealed record HapagPriceQuery(
    string Origin, string Destination, string EquipmentType, int EquipmentUnits,
    int CargoGrossWeight, string WeightUnit, DateOnly EarliestDeparture,
    string CustomerEmail, string ReceiptType, string DeliveryType,
    bool IncludeQuickQuotes, bool IncludeSpot, bool IsHazardous = false);

public sealed record HapagQuotationQuery(
    string OfferId, string CustomerEmail, string ReceivingEmail);

public sealed record ShippingOffersResult(
    bool Success, int StatusCode, string Message, string? Json = null);

public interface IShippingOffersProvider
{
    Task<ShippingOffersResult> ConsultarPreciosAsync(HapagPriceQuery query, CancellationToken token = default);
    Task<ShippingOffersResult> CrearCotizacionAsync(HapagQuotationQuery query, CancellationToken token = default);
}

/// <summary>
/// Hapag-Lloyd Offers v4, Prices API OpenAPI 2.1.4.
/// POST /prices obtiene ofertas; POST /quotations crea una cotización y puede enviar PDF.
/// Ningún método escribe precios en Comercial ni bookings en Operaciones.
/// </summary>
public sealed class HapagLloydOffersProvider(
    IHttpClientFactory httpClients, IConfiguration configuration) : IShippingOffersProvider
{
    public const string HttpClientName = "HapagLloydOffers";
    private const string BaseUrl = "https://api.hlag.com/hlag/external/v2/quotation-booking-engine/external";
    private static readonly Regex Locode = new("^[A-Z0-9]{5}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly string[] EquipmentTypes =
    [
        "22GP", "42GP", "45GP", "22RT", "45RT",
        "22PC", "42PC", "45PC", "22UT", "25UT",
        "42UT", "45UT", "45UP", "22KL", "22TG", "22TN", "22TD"
    ];
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly Queue<DateTimeOffset> DailyCalls = new();
    private static readonly Queue<DateTimeOffset> MinuteCalls = new();
    private static DateTimeOffset _lastCall = DateTimeOffset.MinValue;

    public Task<ShippingOffersResult> ConsultarPreciosAsync(HapagPriceQuery q, CancellationToken token = default)
    {
        ShippingOffersResult Error(string error) => new(false, 400, error);
        var origin = (q.Origin ?? "").Trim().ToUpperInvariant();
        var destination = (q.Destination ?? "").Trim().ToUpperInvariant();
        var equipment = (q.EquipmentType ?? "").Trim().ToUpperInvariant();
        var weightUnit = (q.WeightUnit ?? "").Trim().ToUpperInvariant();
        var receipt = (q.ReceiptType ?? "").Trim().ToUpperInvariant();
        var delivery = (q.DeliveryType ?? "").Trim().ToUpperInvariant();
        var email = (q.CustomerEmail ?? "").Trim();

        if (!Locode.IsMatch(origin) || !Locode.IsMatch(destination))
            return Task.FromResult(Error("Origen y destino deben ser códigos UN/LOCODE de cinco caracteres."));
        if (origin == destination)
            return Task.FromResult(Error("El origen y destino deben ser diferentes."));
        if (!EquipmentTypes.Contains(equipment))
            return Task.FromResult(Error("El tipo de contenedor no está admitido por el contrato de Offers."));
        if (q.EquipmentUnits is < 1 or > 20)
            return Task.FromResult(Error("Indica entre 1 y 20 contenedores."));
        if (q.CargoGrossWeight <= 0 || q.CargoGrossWeight > 1_000_000)
            return Task.FromResult(Error("Ingresa el peso bruto de la carga en KG o LBS."));
        if (weightUnit is not ("KG" or "LBS"))
            return Task.FromResult(Error("La unidad de peso debe ser KG o LBS."));
        if (receipt is not ("CY" or "SD") || delivery is not ("CY" or "SD"))
            return Task.FromResult(Error("El servicio debe ser CY (terminal) o SD (puerta)."));
        if (q.EarliestDeparture < DateOnly.FromDateTime(DateTime.UtcNow).AddDays(4))
            return Task.FromResult(Error("La salida debe ser al menos cuatro días después de la fecha actual (UTC)."));
        if (!IsEmail(email))
            return Task.FromResult(Error("Ingresa el correo de un usuario habilitado en Hapag-Lloyd Online Business."));
        if (!q.IncludeQuickQuotes && !q.IncludeSpot)
            return Task.FromResult(Error("Selecciona Quick Quotes, Quick Quotes Spot o ambos."));

        var products = new List<string>(2);
        if (q.IncludeQuickQuotes) products.Add("QUICK_QUOTES");
        if (q.IncludeSpot) products.Add("QUICK_QUOTES_SPOT");
        var request = new
        {
            placeOfReceipt = new { locode = origin },
            placeOfDelivery = new { locode = destination },
            requestedEquipment = new
            {
                requestedEquipmentSizeType = equipment,
                requestedEquipmentUnits = q.EquipmentUnits,
                isNonOperatingReefer = false,
                shippersOwnedContainer = false
            },
            commodity = new
            {
                // Sin commodityTypeGroup ni commodityTypeGroupNumber: Hapag-Lloyd usa FAK por defecto.
                cargoGrossWeight = q.CargoGrossWeight,
                cargoGrossWeightUnit = weightUnit,
                isHazardous = q.IsHazardous
            },
            receiptTypeAtOrigin = receipt,
            deliveryTypeAtDestination = delivery,
            earliestDepartureDate = q.EarliestDeparture.ToString("yyyy-MM-dd"),
            productIdentifiers = products,
            customerIdentifier = email
        };
        return SendAsync("/prices", request, "Precios obtenidos desde Hapag-Lloyd.", token);
    }

    public Task<ShippingOffersResult> CrearCotizacionAsync(HapagQuotationQuery q, CancellationToken token = default)
    {
        if (!Guid.TryParse(q.OfferId, out var offerId) || offerId == Guid.Empty)
            return Task.FromResult(new ShippingOffersResult(false, 400, "Selecciona una oferta con identificador válido."));
        if (!IsEmail(q.CustomerEmail) || !IsEmail(q.ReceivingEmail))
            return Task.FromResult(new ShippingOffersResult(false, 400, "Revisa los correos del cliente y del destinatario del PDF."));
        var body = new
        {
            offerId = offerId.ToString("D"),
            customerIdentifier = q.CustomerEmail.Trim(),
            receivingEmail = q.ReceivingEmail.Trim()
        };
        return SendAsync("/quotations", body,
            "Cotización solicitada a Hapag-Lloyd. Revisa el número y el correo destinatario.", token);
    }

    private static bool IsEmail(string? s) =>
        !string.IsNullOrWhiteSpace(s) && s.Length <= 254 &&
        MailAddress.TryCreate(s.Trim(), out var parsed) && parsed.Address == s.Trim();

    private async Task<ShippingOffersResult> SendAsync(
        string path, object body, string successMessage, CancellationToken token)
    {
        ShippingOffersResult Error(int status, string message) => new(false, status, message);
        var id = configuration["HapagLloyd:ClientId"] ?? configuration["ShippingLines:HapagLloyd:ClientId"];
        var secret = configuration["HapagLloyd:ClientSecret"] ?? configuration["ShippingLines:HapagLloyd:ClientSecret"];
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(secret))
            return Error(503, "Faltan las credenciales de Hapag-Lloyd en el servidor.");

        await Gate.WaitAsync(token);
        try
        {
            // El plan Tryout permite 40 llamadas/día, 10/minuto y 1/segundo.
            // Se limitan ambos endpoints, sin reintentos automáticos que creen cotizaciones duplicadas.
            var tryout = !string.Equals(configuration["HapagLloyd:OffersPlan"], "Basic", StringComparison.OrdinalIgnoreCase);
            var now = DateTimeOffset.UtcNow;
            while (DailyCalls.Count > 0 && now - DailyCalls.Peek() >= TimeSpan.FromDays(1))
                DailyCalls.Dequeue();
            while (MinuteCalls.Count > 0 && now - MinuteCalls.Peek() >= TimeSpan.FromMinutes(1))
                MinuteCalls.Dequeue();
            if (tryout && (DailyCalls.Count >= 40 || MinuteCalls.Count >= 10 ||
                          now - _lastCall < TimeSpan.FromSeconds(1)))
                return Error(429, "Se alcanzó el límite Tryout local (40/día, 10/minuto, 1/segundo). Intenta nuevamente cuando se libere cuota.");

            using var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + path);
            request.Headers.Add("X-IBM-Client-Id", id);
            request.Headers.Add("X-IBM-Client-Secret", secret);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

            if (tryout)
            {
                DailyCalls.Enqueue(now);
                MinuteCalls.Enqueue(now);
                _lastCall = now;
            }

            using var response = await httpClients.CreateClient(HttpClientName)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            var json = await response.Content.ReadAsStringAsync(token);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter?.Delta;
                return Error(429, retry.HasValue
                    ? $"Hapag-Lloyd aplicó un límite. Reintenta en aproximadamente {Math.Ceiling(retry.Value.TotalSeconds)} segundos."
                    : "Hapag-Lloyd rechazó la consulta por límite de solicitudes.");
            }
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return Error((int)response.StatusCode, "Credenciales o permisos de Offers rechazados por Hapag-Lloyd.");
            if (!response.IsSuccessStatusCode)
                return Error((int)response.StatusCode, ExplainError(response.StatusCode, json));

            // HTTP 204 is a valid no-content response. It must not be confused with
            // a JSON parsing failure or with an upstream HTTP 502.
            if (response.StatusCode == HttpStatusCode.NoContent)
            {
                if (path == "/prices")
                    return new(true, 204,
                        "Hapag-Lloyd respondió HTTP 204 (sin contenido). No se recibieron ofertas para esta consulta.");
                return Error(204,
                    "Hapag-Lloyd respondió HTTP 204 sin número de cotización. Verifica My Quotations antes de volver a generar.");
            }

            // For a successful status with an empty body, report the original HTTP
            // code instead of inventing a 502. Do not claim that there are no prices.
            if (string.IsNullOrWhiteSpace(json))
            {
                string mediaType = response.Content.Headers.ContentType?.MediaType ?? "no informado";
                return Error((int)response.StatusCode,
                    $"Hapag-Lloyd respondió HTTP {(int)response.StatusCode} con el cuerpo vacío (tipo: {mediaType}). " +
                    "No se pudo interpretar una oferta. Comprueba el UN/LOCODE (Shanghái es CNSHA) y vuelve a consultar. " +
                    "Si persiste, revisa la respuesta y el identificador de solicitud en los registros.");
            }
            try
            {
                using var parsed = JsonDocument.Parse(json);
                if (parsed.RootElement.ValueKind != JsonValueKind.Object)
                    return Error(502, "Hapag-Lloyd devolvió un JSON con estructura inesperada.");
                if (path == "/quotations" &&
                    (!parsed.RootElement.TryGetProperty("quotationNumber", out var number) ||
                     number.ValueKind != JsonValueKind.String ||
                     string.IsNullOrWhiteSpace(number.GetString())))
                    return Error(502, "Hapag-Lloyd no devolvió el número de cotización esperado. Verifica la operación en My Quotations antes de reintentar.");
                return new(true, (int)response.StatusCode, successMessage,
                    JsonSerializer.Serialize(parsed.RootElement, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (JsonException)
            {
                return Error(502, "Hapag-Lloyd devolvió una respuesta que no es JSON válido.");
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return Error(504, "La consulta a Hapag-Lloyd excedió el tiempo de espera.");
        }
        catch (HttpRequestException)
        {
            return Error(503, "No fue posible establecer conexión con Hapag-Lloyd Offers.");
        }
        finally
        {
            Gate.Release();
        }
    }

    private static string ExplainError(HttpStatusCode status, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in new[] { "detail", "title", "overarchingErrorReason" })
                    if (root.TryGetProperty(prop, out var value) &&
                        value.ValueKind == JsonValueKind.String &&
                        !string.IsNullOrWhiteSpace(value.GetString()))
                        return $"Offers HTTP {(int)status}: {value.GetString()![..Math.Min(280, value.GetString()!.Length)]}";
            }
        }
        catch (JsonException) { }
        return $"Offers respondió HTTP {(int)status}. Revisa los datos, permisos y la ruta disponible para esta cuenta.";
    }
}
