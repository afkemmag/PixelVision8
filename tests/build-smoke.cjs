const assert = require('node:assert/strict');
const { execFileSync } = require('node:child_process');
const { existsSync, mkdtempSync, readFileSync, rmSync } = require('node:fs');
const { tmpdir } = require('node:os');
const path = require('node:path');

const root = path.resolve(__dirname, '..');
const template = path.join(root, 'Releases/DotnetTemplate');
const gulp = path.join(path.dirname(require.resolve('gulp')), 'bin/gulp.js');
const scratch = mkdtempSync(path.join(tmpdir(), 'pv8-build-smoke-'));
const hive = path.join(scratch, 'template-hive');
const game = path.join(scratch, 'Generated Game');

function run(command, ...args) {
    execFileSync(command, args, { cwd: root, stdio: 'inherit' });
}

function checkCopy(original, copy) {
    assert.deepEqual(readFileSync(path.join(template, copy)), readFileSync(path.join(root, original)), copy);
    console.log(`Verified ${copy}`);
}

try {
    run('dotnet', 'build', 'PixelVision8.sln', '--nologo');
    run(process.execPath, gulp, 'build-csharp-runner-task', 'build-dotnet-template');

    checkCopy('Runners/Desktop/bin/Debug/Pixel Vision 8.dll', 'App/Libs/Pixel Vision 8.dll');
    checkCopy('Content/Effects/crt-lottes-mg.ogl.mgfxo', 'App/Content/Effects/crt-lottes-mg.ogl.mgfxo');
    checkCopy('Build/Templates/Dotnet/App/Content/bios.json', 'App/Content/bios.json');
    checkCopy('Build/Templates/Dotnet/App/Icon.icns', 'App/Icon.icns');
    checkCopy('Build/Templates/Dotnet/.template.config/template.json', '.template.config/template.json');
    checkCopy('Build/Templates/Dotnet/package.json', 'package.json');
    checkCopy('Build/Templates/Dotnet/package-lock.json', 'package-lock.json');

    run('dotnet', 'new', 'install', template, '--debug:custom-hive', hive);
    run('dotnet', 'new', 'pv8-game', '--debug:custom-hive', hive, '--name', 'Generated Game', '--output', game);
    assert.deepEqual(readFileSync(path.join(game, 'package-lock.json')), readFileSync(path.join(template, 'package-lock.json')));
    run('dotnet', 'build', path.join(game, 'App/MyGame.DesktopRunner.csproj'), '--nologo');

    for (const file of [
        'My Game.dll', 'Pixel Vision 8.dll', 'TextCopy.dll',
        'Content/PixelVisionOS/Tools/Game/code.lua', 'Content/PixelVisionOS/Tools/Game/code.cs'
    ]) {
        assert.ok(existsSync(path.join(game, 'App/bin/Debug', file)), `Missing generated output: ${file}`);
    }
    console.log('Runner and generated project build smoke tests passed.');
} finally {
    rmSync(scratch, { recursive: true, force: true });
}
