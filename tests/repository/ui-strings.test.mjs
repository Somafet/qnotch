import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import test from 'node:test';
import { check } from '../../scripts/ui-strings.mjs';

test('the catalogs match the ids both apps use', () => {
    const { problems, codes, used } = check();
    assert.deepEqual(problems, []);
    assert.ok(codes.includes('en') && codes.includes('it'));
    assert.ok(used.windows.size > 1000, 'the Windows app names its text by id');
});

/** A throwaway repository: `files` maps a path to its text, or to a catalog's strings for a path under locales/. */
function repository(files) {
    const root = mkdtempSync(join(tmpdir(), 'qnotch-ui-strings-'));
    for (const [path, content] of Object.entries(files)) {
        mkdirSync(dirname(join(root, path)), { recursive: true });
        const code = path.split('/').at(-1).replace('.json', '');
        writeFileSync(join(root, path), typeof content === 'string' ? content : JSON.stringify({ code, name: code, strings: content }));
    }
    return root;
}

function problemsOf(files) {
    const root = repository(files);
    try { return check(root); }
    finally { rmSync(root, { recursive: true, force: true }); }
}

const code = 'class A { string a = L.T("area.hello"); string b = L.T("area.sent", 1, 2); string c = L.P("area.files", 3); }';
const good = {
    'src/QNotch/A.cs': code,
    'locales/shared/en.json': { 'area.hello': 'Hello' },
    'locales/shared/it.json': { 'area.hello': 'Ciao' },
    'locales/windows/en.json': { 'area.files.one': '1 file', 'area.files.other': '{0} files', 'area.sent': 'Sent {0} to {1}' },
    'locales/windows/it.json': { 'area.files.other': '{0} file', 'area.sent': 'Inviato {0} a {1}' },
};
const withFile = (path, content) => ({ ...good, [path]: content });

test('a complete catalog passes, and a plural member a language leaves out is not missing', () => {
    const { problems, missing } = problemsOf(good);
    assert.deepEqual(problems, []);
    assert.deepEqual(missing.windows.it, []);
});

test('a missing translation is reported and does not fail', () => {
    const { problems, missing } = problemsOf(withFile('locales/windows/it.json', { 'area.sent': '' }));
    assert.deepEqual(problems, []);
    assert.deepEqual(missing.windows.it, ['area.files.one', 'area.files.other', 'area.sent']);
});

const failures = {
    'an id with no English text': [withFile('src/QNotch/B.cs', 'L.T("area.unknown")'), /area\.unknown has no English text for windows/],
    'English text instead of an id': [withFile('src/QNotch/B.cs', 'L.T("Hello there")'), /does not name an id/],
    'an interpolated string': [withFile('src/QNotch/B.cs', 'L.T($"area.{x}")'), /does not name an id/],
    'an id built from parts': [withFile('src/QNotch/B.cs', 'L.T("area.hello" + suffix)'), /does not name an id/],
    'a plural other without the count': [withFile('locales/windows/it.json', { 'area.files.other': 'file' }), /it: area\.files\.other has placeholders \{\} where English has \{0\}/],
    'a plural member with a placeholder English lacks': [withFile('locales/windows/it.json', { 'area.files.one': '{0} file {1}', 'area.files.other': '{0} file' }), /it: area\.files\.one has placeholders \{0\},\{1\} where English has \{0\}/],
    'XAML text instead of an id': [withFile('src/QNotch/B.xaml', `<TextBlock Text="{core:T 'Hello there'}"/>`), /does not name an id/],
    'an unused Windows id': [withFile('locales/windows/en.json', { ...good['locales/windows/en.json'], 'area.unused': 'Unused' }), /area\.unused is used by no windows code/],
    'an unused shared id': [withFile('locales/shared/en.json', { 'area.hello': 'Hello', 'area.orphan': 'Orphan' }), /area\.orphan is used by no code/],
    'different placeholders': [withFile('locales/windows/it.json', { 'area.sent': 'Inviato {0}' }), /it: area\.sent has placeholders \{0\} where English has \{0\},\{1\}/],
    'a placeholder with a format': [withFile('locales/windows/en.json', { ...good['locales/windows/en.json'], 'area.sent': 'Sent {0:N0} to {1}' }), /area\.sent has braces that are not a \{0\} placeholder/],
    'a plural family without other in English': [withFile('locales/windows/en.json', { 'area.files.one': '1 file', 'area.sent': 'Sent {0} to {1}' }), /plural family area\.files has no English area\.files\.other/],
    'part of a plural family without its other': [withFile('locales/windows/it.json', { 'area.files.one': '1 file' }), /it: area\.files\.one is part of a plural family with no area\.files\.other in it/],
    'a plural category the language does not have': [withFile('locales/windows/it.json', { 'area.files.few': '{0} file', 'area.files.other': '{0} file' }), /it: area\.files\.few uses the category few/],
    'unsorted keys': [withFile('locales/windows/it.json', { 'area.sent': 'Inviato {0} a {1}', 'area.files.other': '{0} file' }), /locales\/windows\/it\.json: keys are not sorted/],
    'an invalid id': [withFile('locales/windows/it.json', { 'Area.Sent': 'x' }), /"Area\.Sent" is not a valid id/],
    'a platform text that repeats the shared one': [withFile('locales/windows/it.json', { 'area.hello': 'Ciao' }), /area\.hello repeats the shared text/],
    'a translation of an id English does not have': [withFile('locales/shared/it.json', { 'area.gone': 'Via', 'area.hello': 'Ciao' }), /locales\/shared\/it\.json: area\.gone has no English text/],
    'a platform language with no shared catalog': [withFile('locales/windows/de.json', { 'area.sent': 'Gesendet {0} an {1}' }), /no locales\/shared\/de\.json/],
};

for (const [name, [files, expected]] of Object.entries(failures)) {
    test(`the check fails on ${name}`, () => {
        const { problems } = problemsOf(files);
        assert.ok(problems.some((p) => expected.test(p)), `expected ${expected} in:\n${problems.join('\n')}`);
    });
}

test('the Mac app is checked against its own and the shared catalogs', () => {
    const { problems, used } = problemsOf({
        ...good,
        'src/QNotch.Mac/Sources/QNotchMac/A.swift': 'let a = L.t("area.hello"); let b = L.t("mac.only"); let c = L.p("mac.items", 2); let d = L.en("mac.stored"); let e = L.id("mac.table")',
        'locales/macos/en.json': { 'mac.items.other': '{0} items', 'mac.only': 'Only here', 'mac.stored': 'Stays English', 'mac.table': 'Shown later' },
    });
    assert.deepEqual(problems, []);
    assert.deepEqual([...used.macos].sort(), ['area.hello', 'mac.items.other', 'mac.only', 'mac.stored', 'mac.table']);
});

test('Simplified Chinese only uses other, even for one item', () => {
    const chinese = {
        ...good,
        'locales/shared/zh-Hans.json': { 'area.hello': '你好' },
        'locales/windows/zh-Hans.json': { 'area.files.other': '{0} 个文件', 'area.sent': '已将 {0} 发送给 {1}' },
    };
    const { problems, missing } = problemsOf(chinese);
    assert.deepEqual(problems, []);
    assert.deepEqual(missing.windows['zh-Hans'], []);
    const invalid = problemsOf({
        ...chinese,
        'locales/windows/zh-Hans.json': { 'area.files.one': '一个文件', 'area.files.other': '{0} 个文件' },
    });
    assert.ok(invalid.problems.some(p => p.includes('area.files.one uses the category one')));
});
