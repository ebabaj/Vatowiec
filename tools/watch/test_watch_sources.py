"""Testy czujki na odpowiedziach fikcyjnych, bez sieci: python -m unittest discover -s tools/watch"""

import json
import unittest

import watch_sources as w

LAW = {"kind": "law", "name": "ustawa", "act": "DU/2099/1", "check": "stawki"}


def replies(**pages):
    def get(url):
        for part, content in pages.items():
            if part in url.replace("/", "_"):
                return content if isinstance(content, bytes) else json.dumps(content).encode()
        raise w.SourceError(f"nie pobrano {url}: 503")
    return get


def references(*ids):
    return {"references": {"Akty zmieniające": [{"id": x} for x in ids], "Odesłania": [{"id": "DU/2099/999"}]}}


class WatchTests(unittest.TestCase):
    def test_only_new_law_links_are_changes(self):
        changes, warnings, state = w.check([LAW], {"ustawa": ["DU/2099/2"]}, replies(DU_2099_1=references("DU/2099/2", "DU/2099/3")))
        self.assertEqual(["DU/2099/3"], list(changes[0][1]))
        self.assertEqual([], warnings)
        self.assertEqual(["DU/2099/2", "DU/2099/3"], state["ustawa"])
        self.assertEqual(([], []), w.check([LAW], state, replies(DU_2099_1=references("DU/2099/3")))[:2])

    def test_unavailable_source_is_warning_not_change_and_keeps_others(self):
        other = {**LAW, "name": "druga", "act": "DU/2099/7"}
        changes, warnings, state = w.check([LAW, other], {}, replies(DU_2099_7=references("DU/2099/8")))
        self.assertEqual(["druga"], [x["name"] for x, _ in changes])
        self.assertIn("503", warnings[0])
        self.assertNotIn("ustawa", state)

    def test_changed_page_layout_is_warning(self):
        source = {"kind": "page", "name": "strona", "url": "https://mf.test/wzory", "pattern": r"wzor/(\d+)/", "check": ""}
        self.assertEqual(1, len(w.check([source], {}, replies(wzory=b"<p>Przerwa techniczna</p>"))[1]))
        found = w.check([source], {}, replies(wzory=b'<a href="http://crd.test/wzor/123/">JPK</a>'))[0]
        self.assertEqual(["123"], list(found[0][1]))

    def test_github_skips_only_servers_closed_to_it(self):
        sources = [LAW, {"name": "a", "url": "http://crd.gov.pl/wzor/1/schemat.xsd"}, {"name": "b", "url": "https://api.ksef.mf.gov.pl/openapi.json"}]
        self.assertEqual((["ustawa", "b"], ["a"]), tuple([x["name"] for x in part] for part in w.reachable(sources, True)))
        self.assertEqual([], w.reachable(sources, False)[1])

    def test_openapi_ignores_descriptions_but_follows_schemas(self):
        def spec(description, field):
            return {"paths": {"/x": {"get": {"description": description, "schema": {"$ref": "#/components/schemas/A"}}}},
                    "components": {"schemas": {"A": {"properties": {"b": {"$ref": "#/components/schemas/B"}}}, "B": {"properties": {"description": {"type": field}}}}}}
        source = {"kind": "openapi", "name": "api", "url": "https://ksef.test/openapi", "operations": ["GET /x", "POST /x"], "check": ""}
        first = w.openapi(source, replies(openapi=spec("a", "string")))
        self.assertEqual(first, w.openapi(source, replies(openapi=spec("b", "string"))))
        self.assertNotEqual(first, w.openapi(source, replies(openapi=spec("a", "integer"))))
        self.assertIn("POST /x: brak", first)

    def test_issue_is_created_once_even_when_closed(self):
        created = []

        def run(*arguments):
            if arguments[1] == "create":
                created.append(arguments[arguments.index("--title") + 1])
                return ""
            self.assertIn("all", arguments)
            return json.dumps([{"title": x} for x in created])
        change = [(LAW, {"DU/2099/3": "Akty zmieniające"})]
        self.assertEqual(1, len(w.report(change, run)))
        self.assertEqual([], w.report(change, run))


if __name__ == "__main__":
    unittest.main()
