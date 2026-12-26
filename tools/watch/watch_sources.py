"""Czujka źródeł, od których zależy poprawność VATowca (ADR-098).

    python tools/watch/watch_sources.py            sprawdza i wypisuje wynik
    python tools/watch/watch_sources.py --issues   dodatkowo zakłada zgłoszenia na GitHub (gh)
    python tools/watch/watch_sources.py --save     zapisuje bieżący stan jako znany (po obejrzeniu zmian)

Strony gov.pl nie odpowiadają serwerom GitHuba, więc bieg na GitHubie je pomija i wypisuje, czego nie sprawdził.
Sprawdza je bieg na komputerze w Polsce (to samo polecenie z --issues).

Każde źródło daje zbiór pozycji (akt, plik wzoru, wersja API, skrót operacji). Pozycja spoza `known.json` to zmiana,
czyli jedno zgłoszenie. Źródło niedostępne albo w innym układzie daje ostrzeżenie i kod wyjścia 1, nigdy zgłoszenie:
„nie udało się sprawdzić” to nie to samo co „nic się nie zmieniło”. Czujka niczego w programie nie zmienia.

Pomysł, listę źródeł i sposób odczytu stron MF przejęto z programu eLiczydło (MIT, licenses/eLiczydlo).
"""

import argparse
import concurrent.futures
import datetime
import hashlib
import html
import http.client
import json
import os
import re
import subprocess
import sys
import urllib.parse
import urllib.request
from pathlib import Path

HERE = Path(__file__).resolve().parent
KNOWN = HERE / "known.json"
SOURCES = HERE / "sources.json"
LABEL = "czujka"
# Serwery, które odrzucają połączenia z GitHub Actions (sprawdzone 2026-12-26: dwa biegi, brak odpowiedzi).
CLOSED_TO_GITHUB = ("www.gov.pl", "crd.gov.pl")
ELI = "https://api.sejm.gov.pl/eli/acts/"
# Odnośniki aktu bazowego w ELI, które oznaczają zmianę prawa.
LAW_LINKS = ("Akty zmieniające", "Inf. o tekście jednolitym", "Akty wykonawcze", "Akty uchylające")
PROSE = {"description", "summary", "x-summary", "example", "examples"}


class SourceError(Exception):
    """Źródło niedostępne albo w innym układzie niż oczekiwany."""


def download(url):
    headers = {"Accept": "*/*", "User-Agent": "source-watch"}
    if url.startswith("https://api.github.com/") and os.environ.get("GH_TOKEN"):
        headers["Authorization"] = "Bearer " + os.environ["GH_TOKEN"]
    try:
        with urllib.request.urlopen(urllib.request.Request(url, headers=headers), timeout=60) as response:
            return response.read()
    except (OSError, http.client.HTTPException) as error:
        raise SourceError(f"nie pobrano {url}: {error}") from error


def as_json(url, get):
    try:
        return json.loads(get(url).decode("utf-8-sig"))
    except ValueError as error:
        raise SourceError(f"{url} nie zwrócił danych JSON") from error


def short_hash(value):
    data = value if isinstance(value, bytes) else json.dumps(value, sort_keys=True, ensure_ascii=False).encode("utf-8")
    return hashlib.sha256(data).hexdigest()[:16]


# --- Źródła: każda funkcja zwraca {pozycja: opis} ---


def law(source, get):
    """Akt bazowy: nowe akty zmieniające, wykonawcze i teksty jednolite."""
    links = as_json(ELI + source["act"], get).get("references")
    if not isinstance(links, dict):
        raise SourceError(f"ELI nie podał odnośników aktu {source['act']}")
    return {str(x["id"]): f"{kind}: https://eli.gov.pl/eli/{x['id']}" for kind in LAW_LINKS for x in links.get(kind, []) if x.get("id")}


def titles(source, get):
    """Akty z frazą w tytule (np. coroczne obwieszczenia); wyszukiwarka zaczyna od najnowszych."""
    found = as_json(ELI + "search?" + urllib.parse.urlencode({"title": source["phrase"], "limit": 20}), get).get("items")
    if not isinstance(found, list):
        raise SourceError(f"ELI nie podał listy aktów dla frazy „{source['phrase']}”")
    return {x["ELI"]: x.get("title", "") for x in found if x.get("ELI")}


def page(source, get):
    """Wzory na stronie MF: identyfikatory CRD albo nazwy plików XSD."""
    text = re.sub("[\u200b\ufeff]", "", html.unescape(get(source["url"]).decode("utf-8", "replace")))
    text = re.sub(r"<(?!a\b)[^>]*>", " ", text, flags=re.I)
    return {x: source["url"] for x in re.findall(source["pattern"], text)}


def folder(source, get):
    """Pliki XSD w katalogu repozytorium dokumentacji KSeF."""
    files = as_json(source["url"], get)
    if not isinstance(files, list):
        raise SourceError(f"{source['url']} nie zwrócił listy plików")
    return {x["name"]: x.get("html_url", "") for x in files if x.get("name", "").endswith(".xsd")}


def changelog(source, get):
    """Wersje w dzienniku zmian API KSeF."""
    text = get(source["url"]).decode("utf-8", "replace")
    return {x: source["page"] for x in re.findall(r"^#+\s*Wersja\s+(\d+(?:\.\d+)+)", text, flags=re.M)}


def file_hash(source, get):
    """Wzór, którego kopię ma program: skrót pliku u źródła."""
    content = get(source["url"])
    if not re.search(rb"<(?:[\w.-]+:)?schema[\s>]", content):
        raise SourceError(f"{source['url']} nie jest schematem XSD")
    return {short_hash(content): source["url"]}


def contract(value, inside_properties=False):
    """Treść OpenAPI bez opisów i przykładów, które zmieniają się bez zmiany działania."""
    if isinstance(value, dict):
        return {k: contract(v, k == "properties") for k, v in value.items() if inside_properties or k not in PROSE}
    return [contract(x) for x in value] if isinstance(value, list) else value


def openapi(source, get):
    """Operacje API KSeF, których używa program, razem ze schematami, do których się odwołują."""
    spec = as_json(source["url"], get)
    paths, schemas = spec.get("paths"), spec.get("components", {}).get("schemas", {})
    if not isinstance(paths, dict):
        raise SourceError(f"{source['url']} nie ma listy operacji")
    result = {}
    for operation in source["operations"]:
        method, path = operation.split(" ")
        item = paths.get(path, {}).get(method.lower())
        if item is None:
            result[f"{operation}: brak"] = "operacji nie ma już w opisie API"
            continue
        used, queue = {}, [json.dumps(contract(item))]
        while queue:
            for name in re.findall(r"#/components/schemas/([^\"/]+)", queue.pop()):
                if name not in used:
                    used[name] = contract(schemas.get(name))
                    queue.append(json.dumps(used[name]))
        note = "operacja oznaczona jako wycofywana" if item.get("deprecated") else "zmieniło się żądanie albo odpowiedź"
        result[f"{operation}: {short_hash([contract(item), used])}"] = note
    return result


def yearly(source, get):
    """Od listopada do stycznia: przypomnienie o tym, czego skrypt sam nie odczyta."""
    today = datetime.date.today()
    year = today.year + 1 if today.month >= 11 else today.year if today.month == 1 else None
    return {f"rok {year}": source["what"]} if year else {}


KINDS = {f.__name__: f for f in (law, titles, page, folder, changelog, file_hash, openapi, yearly)}


def reachable(sources, on_github):
    """Dzieli źródła na dostępne z tego miejsca i pominięte."""
    skipped = [x for x in sources if on_github and urllib.parse.urlsplit(x.get("url", "")).hostname in CLOSED_TO_GITHUB]
    return [x for x in sources if x not in skipped], skipped


def check(sources, known, get=download):
    """Zwraca (zmiany, ostrzeżenia, stan). Zmiana: (źródło, {pozycja: opis})."""
    def read(source):
        try:
            return KINDS[source["kind"]](source, get)
        except (SourceError, KeyError, TypeError, AttributeError) as error:
            return error

    changes, warnings, state = [], [], {}
    with concurrent.futures.ThreadPoolExecutor(6) as pool:
        for source, items in zip(sources, pool.map(read, sources)):
            name, before = source["name"], set(known.get(source["name"], []))
            if isinstance(items, Exception):
                warnings.append(f"{name}: {items}")
                continue
            # Nowe rozporządzenie może nie mieć jeszcze żadnego odnośnika; pusta strona wzorów to już błąd odczytu.
            if not items and source["kind"] not in ("yearly", "law"):
                warnings.append(f"{name}: źródło nie podało żadnej pozycji (zmienił się układ strony?)")
                continue
            state[name] = sorted(before | set(items))
            if new := {k: items[k] for k in sorted(set(items) - before)}:
                changes.append((source, new))
    return changes, warnings, state


def issue(source, new):
    """Tytuł jest stały dla tej samej zmiany, więc zgłoszenie nie powtórzy się nawet po zamknięciu."""
    names = list(new)
    more = f" i {len(names) - 3} kolejnych ({short_hash(names)[:6]})" if len(names) > 3 else ""
    title = f"Czujka: {source['name']} — {', '.join(names[:3])}{more}"
    lines = [f"- {k}: {v}" for k, v in new.items()]
    body = "\n".join(["U źródła pojawiło się coś, czego program jeszcze nie zna.", "", *lines, "", f"**Sprawdź:** {source['check']}", "",
        "Po sprawdzeniu (i ewentualnej zmianie programu) zapisz stan: `python tools/watch/watch_sources.py --save`.",
        "", "_Zgłoszenie założyła automatyczna czujka (ADR-098)._"])
    return title[:250], body


def gh(*arguments):
    result = subprocess.run(["gh", *arguments], capture_output=True, text=True, encoding="utf-8")
    if result.returncode != 0:
        raise SourceError(f"gh {arguments[0]} {arguments[1]}: {result.stderr.strip()[:300]}")
    return result.stdout


def report(changes, run=gh):
    """Zakłada zgłoszenia, których jeszcze nie było (także zamkniętych). Zwraca tytuły nowych."""
    existing = {x["title"] for x in json.loads(run("issue", "list", "--state", "all", "--label", LABEL, "--limit", "1000", "--json", "title"))}
    created = []
    for source, new in changes:
        title, body = issue(source, new)
        if title not in existing:
            run("issue", "create", "--label", LABEL, "--title", title, "--body", body)
            created.append(title)
    return created


def main():
    parser = argparse.ArgumentParser(description="Czujka przepisów, wzorów MF i API KSeF")
    parser.add_argument("--issues", action="store_true", help="zakładaj zgłoszenia na GitHub")
    parser.add_argument("--save", action="store_true", help="zapisz bieżący stan jako znany")
    options = parser.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    sources = json.loads(SOURCES.read_text(encoding="utf-8"))
    known = json.loads(KNOWN.read_text(encoding="utf-8")) if KNOWN.exists() else {}
    available, skipped = reachable(sources, os.environ.get("GITHUB_ACTIONS") == "true")
    changes, warnings, state = check(available, known)
    if options.issues:
        try:
            for title in report(changes):
                print(f"NOWE ZGŁOSZENIE  {title}")
        except SourceError as error:
            warnings.append(str(error))
    for source, new in changes:
        print(f"ZMIANA           {issue(source, new)[0]}")
    for warning in warnings:
        print(f"OSTRZEŻENIE      {warning}")
        print("::warning::" + " ".join(warning.split()))
    for source in skipped:
        print(f"POMINIĘTE        {source['name']} (gov.pl nie odpowiada serwerom GitHuba — sprawdź z komputera w Polsce)")
    if skipped:
        print(f"::notice::Nie sprawdzono {len(skipped)} źródeł z gov.pl: " + ", ".join(x["name"] for x in skipped))
    print(f"Źródła: {len(sources)}, sprawdzone: {len(available) - len(warnings)}, pominięte: {len(skipped)}, zmiany: {len(changes)}, ostrzeżenia: {len(warnings)}.")
    if options.save:
        # Źródło, którego nie udało się odczytać, zachowuje poprzedni stan.
        names = {x["name"] for x in sources}
        merged = {k: v for k, v in sorted({**known, **state}.items()) if k in names}
        rows = ",\n".join(f" {json.dumps(k, ensure_ascii=False)}: {json.dumps(v, ensure_ascii=False)}" for k, v in merged.items())
        KNOWN.write_text("{\n" + rows + "\n}\n", encoding="utf-8", newline="\n")
    return 1 if warnings else 0


if __name__ == "__main__":
    sys.exit(main())
