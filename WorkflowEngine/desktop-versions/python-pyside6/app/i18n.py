import json
from pathlib import Path

_DATA = Path(__file__).resolve().parent.parent / 'data'
_dict = json.loads((_DATA / 'i18n.json').read_text(encoding='utf-8'))
catalog = json.loads((_DATA / 'catalog.json').read_text(encoding='utf-8'))['modules']
lang = 'en'
# UI languages: code, name in its own language. Data labels (module/field names) exist in English and Arabic only;
# the other languages show the English data label.
LANGS = [('en', 'English'), ('ar', 'العربية'), ('fr', 'Français'), ('es', 'Español'), ('ur', 'اردو'), ('de', 'Deutsch'), ('it', 'Italiano')]
_CODES = [c for c, _ in LANGS]


def set_lang(l):
    global lang
    lang = l if l in _CODES else 'en'


def rtl():
    return lang in ('ar', 'ur')


def t(key, **vars):
    s = _dict.get(lang, {}).get(key) or _dict['en'].get(key) or key
    for k, v in vars.items():
        s = s.replace('{' + k + '}', str(v))
    return s


def name(o):
    return o['ar'] if lang == 'ar' else o['en']
