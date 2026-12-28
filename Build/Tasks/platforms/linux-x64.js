const gulp = require('gulp');
const { copyFile, readFile, writeFile } = require('node:fs/promises');
const { dirname, join } = require('node:path');

// Adds install.sh and the icon it uses for the applications menu to the Linux build.
gulp.task('linux-bundle', async function () {
  const name = process.env.APP_NAME;

  // The name goes into a shell script and a menu entry.
  if (!/^[A-Za-z0-9][A-Za-z0-9 ._-]*$/.test(name))
    throw new Error('The Linux installer only supports letters, digits, spaces, ".", "_" and "-" in AssemblyName: ' + name);

  const template = await readFile(join(process.env.SCRIPTS, 'Templates/Linux/install.sh'), 'utf8');
  const script = template
    .replaceAll('%appname%', name)
    .replaceAll('%appid%', name.toLowerCase().replaceAll(' ', '-'))
    .replaceAll('\r\n', '\n'); // a checkout on Windows may have changed the line endings

  await writeFile(join(process.env.BUILD_PATH, 'install.sh'), script, { mode: 0o755 });
  await copyFile(join(dirname(process.env.PROJECT), 'Icon.png'), join(process.env.BUILD_PATH, 'Icon.png'));
});
