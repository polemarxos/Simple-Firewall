"""Builds SimpleFirewall/oui.txt.gz (MAC prefix -> short company name) from IEEE's public list.

Usage: python3 tools/make_oui.py oui.csv        (oui.csv from https://standards-oui.ieee.org/oui/oui.csv)
"""
import csv, gzip, re, sys

SUFFIXES = [r",?\s*(inc|inc\.|incorporated|corp|corp\.|corporation|co\.?,?\s*ltd\.?|co\.?|ltd\.?|limited|llc|l\.l\.c\.|gmbh|ag|s\.?a\.?|s\.?p\.?a\.?|b\.?v\.?|n\.?v\.?|oy|ab|as|a/s|plc|pte\.?|pty\.?|sas|s\.r\.l\.|srl|kg|k\.k\.|technologies|technology|electronics|communications|international|holdings|group|company)\.?$"]

def short(name):
    n = " ".join(name.replace("\t", " ").split())
    for _ in range(4):
        before = n
        for s in SUFFIXES:
            n = re.sub(s, "", n, flags=re.I).strip(" ,.-")
        if n == before:
            break
    n = n or name.strip()
    # "SAMSUNG ELECTRO-MECHANICS" -> "Samsung Electro-Mechanics"; short acronyms (HP, LG, ZTE, AVM) stay as they are
    if n.isupper():
        n = " ".join("-".join(p if len(p) <= 3 else p.title() for p in w.split("-")) for w in n.split())
    return n

def main(src, dst="SimpleFirewall/oui.txt.gz"):
    rows = {}
    with open(src, newline="", encoding="utf-8") as f:
        for r in csv.DictReader(f):
            if r["Registry"] != "MA-L":
                continue
            p = r["Assignment"].strip().upper()
            if r["Organization Name"].startswith("IEEE Registration Authority"):
                continue        # a block split into smaller ones: the maker isn't known from 6 digits
            if len(p) == 6 and all(c in "0123456789ABCDEF" for c in p):
                rows[p] = short(r["Organization Name"])
    lines = "".join(f"{p}\t{rows[p]}\n" for p in sorted(rows))
    with gzip.GzipFile(dst, "wb", compresslevel=9, mtime=0) as g:
        g.write(lines.encode("utf-8"))
    print(len(rows), "prefixes ->", dst)

if __name__ == "__main__":
    main(*sys.argv[1:])
