namespace CadastralMap.Core.Geo;

/// <summary>
/// Proiezione trasversa di Mercatore con le serie di Krüger al 6° ordine
/// (precisione sub-millimetrica entro qualche grado dal meridiano centrale).
/// </summary>
public sealed class TransverseMercator
{
    private readonly Ellipsoid _ell;
    private readonly double _lon0Rad, _k0, _fe, _fn;
    private readonly double _n, _bigA;
    private readonly double[] _alpha = new double[7];
    private readonly double[] _beta = new double[7];

    public double CentralMeridianDeg { get; }

    public TransverseMercator(Ellipsoid ell, double lon0Deg, double k0, double falseEasting, double falseNorthing)
    {
        _ell = ell;
        CentralMeridianDeg = lon0Deg;
        _lon0Rad = lon0Deg * Math.PI / 180.0;
        _k0 = k0; _fe = falseEasting; _fn = falseNorthing;
        double n = ell.F / (2 - ell.F);
        _n = n;
        double n2 = n * n, n3 = n2 * n, n4 = n3 * n, n5 = n4 * n, n6 = n5 * n;
        _bigA = ell.A / (1 + n) * (1 + n2 / 4 + n4 / 64 + n6 / 256);

        _alpha[1] = n / 2 - 2 * n2 / 3 + 5 * n3 / 16 + 41 * n4 / 180 - 127 * n5 / 288 + 7891 * n6 / 37800;
        _alpha[2] = 13 * n2 / 48 - 3 * n3 / 5 + 557 * n4 / 1440 + 281 * n5 / 630 - 1983433 * n6 / 1935360;
        _alpha[3] = 61 * n3 / 240 - 103 * n4 / 140 + 15061 * n5 / 26880 + 167603 * n6 / 181440;
        _alpha[4] = 49561 * n4 / 161280 - 179 * n5 / 168 + 6601661 * n6 / 7257600;
        _alpha[5] = 34729 * n5 / 80640 - 3418889 * n6 / 1995840;
        _alpha[6] = 212378941 * n6 / 319334400;

        _beta[1] = n / 2 - 2 * n2 / 3 + 37 * n3 / 96 - n4 / 360 - 81 * n5 / 512 + 96199 * n6 / 604800;
        _beta[2] = n2 / 48 + n3 / 15 - 437 * n4 / 1440 + 46 * n5 / 105 - 1118711 * n6 / 3870720;
        _beta[3] = 17 * n3 / 480 - 37 * n4 / 840 - 209 * n5 / 4480 + 5569 * n6 / 90720;
        _beta[4] = 4397 * n4 / 161280 - 11 * n5 / 504 - 830251 * n6 / 7257600;
        _beta[5] = 4583 * n5 / 161280 - 108847 * n6 / 3991680;
        _beta[6] = 20648693 * n6 / 638668800;
    }

    /// <summary>Da latitudine/longitudine (gradi) a Est/Nord (metri).</summary>
    public (double E, double N) Forward(double latDeg, double lonDeg)
    {
        double phi = latDeg * Math.PI / 180.0;
        double lam = lonDeg * Math.PI / 180.0 - _lon0Rad;
        double e = Math.Sqrt(_ell.E2);
        // latitudine conforme
        double sinPhi = Math.Sin(phi);
        double t = Math.Sinh(Atanh(sinPhi) - e * Atanh(e * sinPhi));
        double xiP = Math.Atan2(t, Math.Cos(lam));
        double etaP = Atanh(Math.Sin(lam) / Math.Sqrt(1 + t * t));
        double xi = xiP, eta = etaP;
        for (int j = 1; j <= 6; j++)
        {
            xi += _alpha[j] * Math.Sin(2 * j * xiP) * Math.Cosh(2 * j * etaP);
            eta += _alpha[j] * Math.Cos(2 * j * xiP) * Math.Sinh(2 * j * etaP);
        }
        return (_fe + _k0 * _bigA * eta, _fn + _k0 * _bigA * xi);
    }

    /// <summary>Da Est/Nord (metri) a latitudine/longitudine (gradi).</summary>
    public (double Lat, double Lon) Inverse(double easting, double northing)
    {
        double xi = (northing - _fn) / (_k0 * _bigA);
        double eta = (easting - _fe) / (_k0 * _bigA);
        double xiP = xi, etaP = eta;
        for (int j = 1; j <= 6; j++)
        {
            xiP -= _beta[j] * Math.Sin(2 * j * xi) * Math.Cosh(2 * j * eta);
            etaP -= _beta[j] * Math.Cos(2 * j * xi) * Math.Sinh(2 * j * eta);
        }
        double tau0 = Math.Sin(xiP) / Math.Sqrt(Math.Sinh(etaP) * Math.Sinh(etaP) + Math.Cos(xiP) * Math.Cos(xiP));
        // iterazione di Newton per tau = tan(phi)
        double e2 = _ell.E2, e = Math.Sqrt(e2);
        double tau = tau0;
        for (int i = 0; i < 8; i++)
        {
            double sigma = Math.Sinh(e * Atanh(e * tau / Math.Sqrt(1 + tau * tau)));
            double tauP = tau * Math.Sqrt(1 + sigma * sigma) - sigma * Math.Sqrt(1 + tau * tau);
            double dTau = (tau0 - tauP) / Math.Sqrt(1 + tauP * tauP)
                          * (1 + (1 - e2) * tau * tau) / ((1 - e2) * Math.Sqrt(1 + tau * tau));
            tau += dTau;
            if (Math.Abs(dTau) < 1e-14) break;
        }
        double phi = Math.Atan(tau);
        double lam = Math.Atan2(Math.Sinh(etaP), Math.Cos(xiP));
        return (phi * 180.0 / Math.PI, (lam + _lon0Rad) * 180.0 / Math.PI);
    }

    private static double Atanh(double x) => 0.5 * Math.Log((1 + x) / (1 - x));
}
