// ADR-064: nakładka konsolowa na niezmieniony generator wizualizacji PDF Ministerstwa Finansów
// (https://github.com/CIRFMF/ksef-pdf-generator). Kod MF jest dołączany przy budowie z przypiętego
// commita; tutaj jest wyłącznie przekazanie danych: XML na standardowym wejściu, PDF na wyjściu.
//
// Użycie: ksef-pdf.exe [--ksef-number <nr> [--qr-url <link KOD I>]] [--acquisition-date <tekst>] [--creator <tekst>] [--watermark <tekst>] < faktura.xml > faktura.pdf
//         ksef-pdf.exe --version
//
// Link KOD I liczy VATowiec (C#), nie ta nakładka. Program nie łączy się z siecią i nie zapisuje plików.
import { generateInvoice } from './mf/src/lib-public/index';
// Plik zapisuje Build-KsefPdf.ps1 z przypiętą wersją i commitem generatora MF.
import { MF_COMMIT, MF_VERSION } from './build-info';

// Generator MF czyta plik przez FileReader (API przeglądarki), którego Node nie ma.
class NodeFileReader {
  result: string | null = null;
  onload: ((event: { target: NodeFileReader }) => void) | null = null;
  onerror: ((event: unknown) => void) | null = null;

  readAsText(blob: Blob, encoding?: string): void {
    blob
      .arrayBuffer()
      .then((buffer) => {
        this.result = new TextDecoder(encoding ?? 'utf-8').decode(buffer);
        this.onload?.({ target: this });
      })
      .catch((error) => this.onerror?.(error));
  }
}

(globalThis as any).FileReader ??= NodeFileReader;

interface Options {
  ksefNumber?: string;
  qrUrl?: string;
  acquisitionDate?: string;
  creator?: string;
  watermark?: string;
}

function fail(message: string, code = 2): never {
  process.stderr.write(message + '\n');
  process.exit(code);
}

function parse(args: string[]): Options {
  const names: Record<string, keyof Options> = {
    '--ksef-number': 'ksefNumber',
    '--qr-url': 'qrUrl',
    '--acquisition-date': 'acquisitionDate',
    '--creator': 'creator',
    '--watermark': 'watermark',
  };
  const result: Options = {};
  for (let i = 0; i < args.length; i += 2) {
    const name = names[args[i]];
    if (!name || i + 1 >= args.length) fail(`Nieznany albo niepełny parametr: ${args[i]}`);
    result[name] = args[i + 1];
  }
  return result;
}

async function readInput(): Promise<Buffer> {
  const chunks: Buffer[] = [];
  for await (const chunk of process.stdin) chunks.push(chunk as Buffer);
  return Buffer.concat(chunks);
}

async function main(): Promise<void> {
  const args = process.argv.slice(2);
  if (args.length === 1 && args[0] === '--version') {
    process.stdout.write(JSON.stringify({ mfVersion: MF_VERSION, mfCommit: MF_COMMIT, node: process.version }) + '\n');
    return;
  }
  const options = parse(args);
  // Faktura z KSeF: numer i link KOD I. Dokument zbudowany z tabel VATowca (ADR-065): sam numer KSeF z dokumentu
  // albo nic — generator MF rysuje kod QR tylko z linkiem, a numer w nagłówku tylko, gdy go dostanie.
  if (options.qrUrl && !options.ksefNumber) fail('Parametr --qr-url wymaga --ksef-number.');
  const xml = await readInput();
  if (xml.length === 0) fail('Brak pliku XML na standardowym wejściu.');

  const base64 = await generateInvoice(
    new File([xml], 'faktura.xml', { type: 'application/xml' }),
    {
      nrKSeF: options.ksefNumber ?? '',
      qrCode: options.qrUrl,
      acDate: options.acquisitionDate,
      creator: options.creator,
      // ADR-065: dokument z tabel bez oryginału z KSeF — znak wodny (wbudowana opcja generatora MF).
      watermark: options.watermark,
    },
    'base64'
  );
  const pdf = Buffer.from(base64, 'base64');
  await new Promise<void>((resolve, reject) => process.stdout.write(pdf, (error) => (error ? reject(error) : resolve())));
}

main().catch((error: unknown) => fail(error instanceof Error ? error.message : String(error), 1));
