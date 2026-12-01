using System;
using System.Collections.Generic;
using System.Security.Cryptography;

namespace AtilsonCargoSpa.Services
{
    /// <summary>
    /// MVP de GPS por enlace temporal, sin tablas ni cuentas de conductor.
    /// Guarda únicamente la última posición en memoria. Al reiniciar ATILSON, expirar
    /// el enlace o detener la transmisión, se elimina la ubicación.
    /// No confundir con seguimiento persistente ni en segundo plano.
    /// </summary>
    public sealed class SeguimientoCamionService
    {
        private readonly object _candado = new();
        private readonly Dictionary<string, Sesion> _sesiones = new(StringComparer.Ordinal);
        private readonly Dictionary<(int Operacion, int Unidad), string> _porUnidad = new();

        private sealed class Sesion
        {
            public required string Token { get; init; }
            public required int IdOperacion { get; init; }
            public required int IdUnidad { get; init; }
            public required string Booking { get; init; }
            public required DateTimeOffset Expira { get; init; }
            public PosicionGps? Ultima { get; set; }
        }

        public sealed record PosicionGps(
            double Lat, double Lon, double? PrecisionMetros, double? VelocidadKmh,
            DateTimeOffset FechaUtc);

        public sealed record EnlaceGps(string Token, string Booking, DateTimeOffset Expira);
        public sealed record EstadoGps(bool Habilitado, bool EnLinea, PosicionGps? Posicion, DateTimeOffset? Expira);

        private void Depurar()
        {
            var ahora = DateTimeOffset.UtcNow;
            var vencidas = new List<string>();
            foreach (var par in _sesiones)
                if (par.Value.Expira <= ahora) vencidas.Add(par.Key);
            foreach (var token in vencidas) Eliminar(token);
        }

        private void Eliminar(string token)
        {
            if (!_sesiones.Remove(token, out var sesion)) return;
            var llave = (sesion.IdOperacion, sesion.IdUnidad);
            if (_porUnidad.TryGetValue(llave, out var actual) && actual == token)
                _porUnidad.Remove(llave);
        }

        public EnlaceGps Crear(int idOperacion, int? idUnidad, string booking)
        {
            lock (_candado)
            {
                Depurar();
                var llave = (idOperacion, idUnidad ?? 0);
                // Volver a pulsar "Generar enlace GPS" no invalida el enlace
                // que el conductor ya recibió. Se reutiliza hasta caducar o revocarse.
                if (_porUnidad.TryGetValue(llave, out var anterior) &&
                    _sesiones.TryGetValue(anterior, out var activa))
                    return new EnlaceGps(activa.Token, activa.Booking, activa.Expira);

                var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                var sesion = new Sesion
                {
                    Token = token,
                    IdOperacion = idOperacion,
                    IdUnidad = idUnidad ?? 0,
                    Booking = (booking ?? "S/N").Trim().ToUpperInvariant(),
                    Expira = DateTimeOffset.UtcNow.AddHours(8)
                };
                _sesiones[token] = sesion;
                _porUnidad[llave] = token;
                return new EnlaceGps(token, sesion.Booking, sesion.Expira);
            }
        }

        public EnlaceGps? ObtenerEnlace(string? token)
        {
            lock (_candado)
            {
                Depurar();
                return token != null && _sesiones.TryGetValue(token, out var sesion)
                    ? new EnlaceGps(sesion.Token, sesion.Booking, sesion.Expira) : null;
            }
        }

        public EstadoGps Consultar(int idOperacion, int? idUnidad)
        {
            lock (_candado)
            {
                Depurar();
                if (!_porUnidad.TryGetValue((idOperacion, idUnidad ?? 0), out var token) ||
                    !_sesiones.TryGetValue(token, out var sesion))
                    return new EstadoGps(false, false, null, null);

                var enLinea = sesion.Ultima != null &&
                    DateTimeOffset.UtcNow - sesion.Ultima.FechaUtc < TimeSpan.FromSeconds(45);
                return new EstadoGps(true, enLinea, sesion.Ultima, sesion.Expira);
            }
        }

        public bool Actualizar(string? token, double lat, double lon,
            double? precisionMetros, double? velocidadMetrosPorSegundo)
        {
            if (!double.IsFinite(lat) || lat is < -90 or > 90 ||
                !double.IsFinite(lon) || lon is < -180 or > 180 ||
                (precisionMetros.HasValue && (!double.IsFinite(precisionMetros.Value) ||
                    precisionMetros.Value < 0 || precisionMetros.Value > 100000)) ||
                (velocidadMetrosPorSegundo.HasValue &&
                    (!double.IsFinite(velocidadMetrosPorSegundo.Value) ||
                     velocidadMetrosPorSegundo.Value < 0 || velocidadMetrosPorSegundo.Value > 100)))
                return false;

            lock (_candado)
            {
                Depurar();
                if (token == null || !_sesiones.TryGetValue(token, out var sesion))
                    return false;
                sesion.Ultima = new PosicionGps(lat, lon,
                    precisionMetros, velocidadMetrosPorSegundo * 3.6,
                    DateTimeOffset.UtcNow);
                return true;
            }
        }

        public bool Detener(string? token)
        {
            lock (_candado)
            {
                Depurar();
                if (token == null || !_sesiones.ContainsKey(token)) return false;
                Eliminar(token);
                return true;
            }
        }

        public void Revocar(int idOperacion, int? idUnidad)
        {
            lock (_candado)
            {
                Depurar();
                if (_porUnidad.TryGetValue((idOperacion, idUnidad ?? 0), out var token))
                    Eliminar(token);
            }
        }
    }
}
