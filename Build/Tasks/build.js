const gulp = require('gulp');
const { spawn } = require('node:child_process');
const { readdir, rm } = require('node:fs/promises');
const { join } = require('node:path');

gulp.task('build-next-platform', function(callback)
{
  // Get the list of platforms
  var platforms = process.env.PLATFORMS.split(",");

  const index = platforms.indexOf(process.env.CURRENT_PLATFORM) + 1;

  // Save the value for the next run
  process.env.CURRENT_PLATFORM = platforms[index]
  process.env.BUILD_PATH = process.env.STAGING + process.env.CURRENT_PLATFORM + "/";

  console.log("Preparing to build", process.env.CURRENT_PLATFORM, "at", process.env.BUILD_PATH);

  callback();
});

gulp.task('build-clean', function () {
  return rm(process.env.BUILD_PATH, { recursive: true, force: true });
})

// TODO need to modify the bios to load the game

gulp.task('build-publish', function () {
  return spawn('dotnet', [
    'publish', process.env.PROJECT,
    '--configuration', 'Release',
    '--runtime', process.env.CURRENT_PLATFORM,
    '--output', process.env.BUILD_PATH
  ], { stdio: 'inherit' });
});

gulp.task('post-build-clean', async function () {
  const dir = process.env.BUILD_PATH;
  const entries = await readdir(dir, { withFileTypes: true });
  await Promise.all(entries
    .filter(({ name }) => /^[^.].*\.(bak|pdb)$/.test(name))
    .map(({ name }) => rm(join(dir, name), { recursive: true, force: true })));
});

gulp.task("build", gulp.series('build-next-platform', 'build-clean', 'build-publish', 'post-build-clean'));