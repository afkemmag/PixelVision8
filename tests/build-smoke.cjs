const assert = require('node:assert/strict');
const { execFileSync } = require('node:child_process');
const { existsSync, mkdtempSync, readdirSync, readFileSync, rmSync } = require('node:fs');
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

function filesUnder(dir) {
    return readdirSync(dir, { recursive: true, withFileTypes: true })
        .filter((entry) => entry.isFile())
        .map((entry) => path.relative(dir, path.join(entry.parentPath, entry.name)));
}

// Pixel Vision OS ships with the Desktop runner only, mounted at /PixelVisionOS/.
function checkPixelVisionOS() {
    const source = path.join(root, 'Disks/PixelVisionOS/System');
    const output = path.join(root, 'Runners/Desktop/bin/Debug/Content/PixelVisionOS');
    const files = filesUnder(source).filter((file) => !file.endsWith('.bak'));
    assert.ok(files.length > 0, 'No Pixel Vision OS files found');
    for (const file of files) {
        assert.deepEqual(readFileSync(path.join(output, file)), readFileSync(path.join(source, file)), `PixelVisionOS/${file}`);
    }
    const bios = JSON.parse(readFileSync(path.join(root, 'Content/bios.json'), 'utf8'));
    assert.match(bios.AutoRun, /^\/PixelVisionOS\//, 'bios.json AutoRun should point into the OS');
    const autoRun = path.join(output, bios.AutoRun.replace(/^\/PixelVisionOS\//, ''));
    assert.ok(existsSync(path.join(autoRun, 'info.json')), `AutoRun target missing from output: ${bios.AutoRun}`);
    console.log(`Verified ${files.length} Pixel Vision OS files and AutoRun ${bios.AutoRun}`);
}

try {
    run('dotnet', 'build', 'PixelVision8.sln', '--nologo');
    checkPixelVisionOS();
    run(process.execPath, gulp, 'build-csharp-runner-task', 'build-dotnet-template');

    checkCopy('Runners/Desktop/bin/Debug/Pixel Vision 8.dll', 'App/Libs/Pixel Vision 8.dll');
    checkCopy('Content/Effects/crt-lottes-mg.ogl.mgfxo', 'App/Content/Effects/crt-lottes-mg.ogl.mgfxo');
    checkCopy('Build/Templates/Dotnet/App/Content/bios.json', 'App/Content/bios.json');
    checkCopy('Build/Templates/Dotnet/App/Icon.icns', 'App/Icon.icns');
    checkCopy('Build/Templates/Linux/install.sh', 'Build/Templates/Linux/install.sh');
    checkCopy('Build/Tasks/platforms/linux-x64.js', 'Build/Tasks/platforms/linux-x64.js');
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
    assert.ok(!existsSync(path.join(game, 'App/bin/Debug/Content/PixelVisionOS/Tools/WorkspaceTool')),
        'Generated games must not include Pixel Vision OS');
    console.log('Runner and generated project build smoke tests passed.');
} finally {
    rmSync(scratch, { recursive: true, force: true });
}
