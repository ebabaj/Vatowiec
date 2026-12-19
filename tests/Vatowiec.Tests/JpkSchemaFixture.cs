using System.Text;
using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// Wymyślone wzory do testów ADR-089: następna wersja księgi z nowym polem i zupełnie nowy plik „flota” ze środków trwałych. Takich wzorów MF nie ogłosiło.
internal static class JpkSchemaFixture
{
    public const string LedgerName = "JPK_PKPIR_4.xsd";
    public const string FleetName = "JPK_FLOTA_1.xsd";
    public const string TypesName = "TypyFloty.xsd";

    public static byte[] Ledger()
    {
        Assert.True(MfSchemas.TryRead("JPK_PKPIR_3.xsd", out var content));
        var text = Encoding.UTF8.GetString(content).ReplaceLineEndings("\n");
        string Once(string old, string now)
        {
            Assert.Equal(2, text.Split(old).Length);
            return text.Replace(old, now, StringComparison.Ordinal);
        }
        text = text.Replace("http://jpk.mf.gov.pl/wzor/2024/10/30/10302/", "http://jpk.example.pl/wzor/ksiega4/", StringComparison.Ordinal);
        text = Once("JPK_PKPIR (3)", "JPK_PKPIR (4)");
        text = Once("<xsd:enumeration value=\"3\"/>", "<xsd:enumeration value=\"4\"/>");
        text = Once("<xsd:documentation>Uwagi</xsd:documentation>", "<xsd:documentation>Uwagi do wpisu</xsd:documentation>");
        var at = text.IndexOf("</xsd:element>", text.IndexOf("name=\"K_17\"", StringComparison.Ordinal), StringComparison.Ordinal) + "</xsd:element>".Length;
        return Encoding.UTF8.GetBytes(text.Insert(at, """<xsd:element name="K_18" type="tns:TKwotowy"><xsd:annotation><xsd:documentation>Premia cyfrowa</xsd:documentation></xsd:annotation></xsd:element>"""));
    }

    public static byte[] Types() => Encoding.UTF8.GetBytes("""
        <xsd:schema xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns="http://jpk.example.pl/typy/" targetNamespace="http://jpk.example.pl/typy/" elementFormDefault="qualified">
          <xsd:simpleType name="TPaliwo"><xsd:restriction base="xsd:string">
            <xsd:enumeration value="B"><xsd:annotation><xsd:documentation>benzyna</xsd:documentation></xsd:annotation></xsd:enumeration>
            <xsd:enumeration value="E"><xsd:annotation><xsd:documentation>energia elektryczna</xsd:documentation></xsd:annotation></xsd:enumeration>
          </xsd:restriction></xsd:simpleType>
        </xsd:schema>
        """);

    public static byte[] Fleet() => Encoding.UTF8.GetBytes("""
        <xsd:schema xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:tns="http://jpk.example.pl/wzor/flota1/" xmlns:typy="http://jpk.example.pl/typy/" targetNamespace="http://jpk.example.pl/wzor/flota1/" elementFormDefault="qualified">
          <xsd:import namespace="http://jpk.example.pl/typy/" schemaLocation="http://jpk.example.pl/schematy/TypyFloty.xsd"/>
          <xsd:simpleType name="TKod"><xsd:restriction base="xsd:string"><xsd:enumeration value="JPK_FLOTA"/></xsd:restriction></xsd:simpleType>
          <xsd:element name="JPK"><xsd:annotation><xsd:documentation>Pojazdy firmy</xsd:documentation></xsd:annotation><xsd:complexType><xsd:sequence>
            <xsd:element name="Naglowek"><xsd:complexType><xsd:sequence>
              <xsd:element name="KodFormularza"><xsd:complexType><xsd:simpleContent><xsd:extension base="tns:TKod">
                <xsd:attribute name="kodSystemowy" type="xsd:string" use="required" fixed="JPK_FLOTA (1)"/><xsd:attribute name="wersjaSchemy" type="xsd:string" use="required" fixed="1-0"/>
              </xsd:extension></xsd:simpleContent></xsd:complexType></xsd:element>
              <xsd:element name="WariantFormularza"><xsd:simpleType><xsd:restriction base="xsd:byte"><xsd:enumeration value="1"/></xsd:restriction></xsd:simpleType></xsd:element>
              <xsd:element name="CelZlozenia" type="xsd:byte"/><xsd:element name="DataWytworzeniaJPK" type="xsd:dateTime"/>
              <xsd:element name="DataOd" type="xsd:date"/><xsd:element name="DataDo" type="xsd:date"/><xsd:element name="KodUrzedu" type="xsd:string"/>
            </xsd:sequence></xsd:complexType></xsd:element>
            <xsd:element name="Podmiot1"><xsd:complexType><xsd:sequence><xsd:element name="NIP" type="xsd:string"/><xsd:element name="Nazwa" type="xsd:string"/></xsd:sequence></xsd:complexType></xsd:element>
            <xsd:element name="Pojazd" minOccurs="0" maxOccurs="unbounded"><xsd:complexType><xsd:sequence>
              <xsd:element name="Lp" type="xsd:positiveInteger"/><xsd:element name="Nazwa" type="xsd:string"/>
              <xsd:element name="Paliwo" type="typy:TPaliwo"><xsd:annotation><xsd:documentation>Rodzaj paliwa</xsd:documentation></xsd:annotation></xsd:element>
              <xsd:element name="Przebieg" type="xsd:nonNegativeInteger" minOccurs="0"/>
            </xsd:sequence></xsd:complexType></xsd:element>
            <xsd:element name="LiczbaPojazdow" type="xsd:nonNegativeInteger"/>
          </xsd:sequence></xsd:complexType></xsd:element>
        </xsd:schema>
        """);

    public static readonly OwnField Bonus = new(OwnFieldPlaces.Kpir, "premia", "Premia cyfrowa", OwnFieldKinds.Amount);
    public static readonly OwnField Fuel = new(OwnFieldPlaces.Asset, "paliwo", "Paliwo", OwnFieldKinds.Choice, ["benzyna", "prąd"]);
    public static readonly OwnField Mileage = new(OwnFieldPlaces.Asset, "przebieg", "Przebieg", OwnFieldKinds.Amount);

    // Ustawienia, które administrator wpisuje na ekranie dla nowego pliku — nagłówek ma te same drogi co księga, więc przechodzi z niej sam.
    public static JpkDefinition FleetSettings(JpkDefinition x) => x with
    {
        Name = "Pojazdy firmy",
        FromPeriod = 202601,
        Modes = [JpkModes.Yearly, JpkModes.OnDemand],
        Fields =
        [
            .. x.Fields, new("Podmiot1/NIP", "firma.nip"), new("Podmiot1/Nazwa", "firma.nazwa"), new("Pojazd", Source: "srodki", Condition: "LEWY(srodek.symbol; 1) = \"7\""),
            new("Pojazd/Lp", "srodek.lp"), new("Pojazd/Nazwa", "srodek.nazwa"), new("Pojazd/Paliwo", "SŁOWNIK(\"paliwa\"; srodek.pole.paliwo)", JpkMissing.Block, "Uzupełnij paliwo pojazdu."),
            new("Pojazd/Przebieg", "srodek.pole.przebieg", JpkMissing.Remind, "Brak przebiegu."), new("LiczbaPojazdow", "LICZBA(srodki; LEWY(srodek.symbol; 1) = \"7\")")
        ],
        Dictionaries = [new("paliwa", [new("benzyna", "B"), new("prąd", "E")])]
    };
}
