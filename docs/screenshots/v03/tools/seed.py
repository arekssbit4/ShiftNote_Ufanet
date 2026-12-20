"""Fictional demo data seeder for the v0.3 screenshot pack (DB shiftnote_docs only).

Credentials come from env SN_LOGIN / SN_PASS; nothing secret is written anywhere.
Usage: python seed.py <phase>
  base            5 notes (tags/statuses/reminders) for the main-list frames
  soon <tag> <text> <seconds>   note whose reminder fires in <seconds>
"""
import json
import os
import sys
import urllib.request
import urllib.error
from datetime import datetime, timedelta, timezone

BASE = "http://localhost:5285"
LOGIN = os.environ["SN_LOGIN"]
PASS = os.environ["SN_PASS"]


def call(method, path, body=None, token=None):
    data = None if body is None else json.dumps(body).encode("utf-8")
    req = urllib.request.Request(BASE + path, data=data, method=method)
    req.add_header("Content-Type", "application/json")
    if token:
        req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req, timeout=20) as resp:
            raw = resp.read().decode("utf-8")
            return resp.status, (json.loads(raw) if raw else None)
    except urllib.error.HTTPError as e:
        raw = e.read().decode("utf-8", "replace")
        raise SystemExit(f"HTTP {e.code} {method} {path}: {raw[:400]}")


def iso(dt):
    return dt.astimezone(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def login():
    status, res = call("POST", "/api/auth/login", {"login": LOGIN, "password": PASS})
    assert status == 200, status
    return res["accessToken"]


def create(token, text, tag, remind_utc=None):
    body = {"text": text, "tag": tag, "remindAt": iso(remind_utc) if remind_utc else None}
    status, note = call("POST", "/api/notes", body, token)
    return note


def show(note, label=""):
    print(f"{label} id={note['id']} ticket={note['ticketNo']} tag={note['tag']} status={note['status']} "
          f"cb={note['cbState']} remind={note['remindAt']} overdue={note['isOverdue']}")


def base():
    token = login()
    now = datetime.now(timezone.utc)

    # Order of creation defines ticket numbers; the list shows newest first.
    n_done = create(token, "Тариф «Домашний» — разъяснить условия и стоимость.", "drugoe")
    show(n_done, "drugoe(done)")
    _, n_done = call("PATCH", f"/api/notes/{n_done['id']}/status", {"status": "done"}, token)
    show(n_done, "drugoe(done)")

    n_cb = create(token, "Жалоба на качество связи: прерывается звук при разговоре.", "zhaloba", now + timedelta(minutes=25))
    show(n_cb, "zhaloba(cb-done)")
    _, n_cb = call("PATCH", f"/api/notes/{n_cb['id']}/reminder", {"action": "done"}, token)
    show(n_cb, "zhaloba(cb-done)")

    n_fill = create(token, "Настроить переадресацию на добавочный 204.", "nastroika")
    show(n_fill, "nastroika")

    n_opl = create(token, "Абонент просит уточнить сумму по счёту за декабрь.", "oplata", now + timedelta(minutes=70))
    show(n_opl, "oplata(countdown)")

    n_av = create(token, "Не работает интернет в офисе, проверить линию и роутер.", "avaria", now + timedelta(minutes=35))
    show(n_av, "avaria(countdown)")


def soon():
    tag, text, seconds = sys.argv[2], sys.argv[3], int(sys.argv[4])
    token = login()
    due = datetime.now(timezone.utc) + timedelta(seconds=seconds)
    note = create(token, text, tag, due)
    show(note, "soon")


if __name__ == "__main__":
    phase = sys.argv[1] if len(sys.argv) > 1 else ""
    if phase == "base":
        base()
    elif phase == "soon":
        soon()
    else:
        raise SystemExit("unknown phase")
