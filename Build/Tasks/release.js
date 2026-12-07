const gulp = require('gulp');
const zip = require('gulp-zip').default;
const { rm } = require('node:fs/promises');
const { join } = require('node:path');

gulp.task('release-clean', function () {
    const platform = process.env.CURRENT_PLATFORM;
    const options = { recursive: true, force: true };
    return Promise.all([
      rm(join(process.env.FINAL, platform), options),
      rm(join(process.env.FINAL, zipName(platform)), options)
    ]);
  });

function zipName(platform)
{
  
  var nameSplit = platform.split("-")[0];

  if(platform == 'osx-x64')
  {
    nameSplit = "macOS"
  }
  else if(platform == 'linux-arm64')
  {
    nameSplit = 'Linux Arm64'
  }
  else
  {
    nameSplit.charAt(0).toUpperCase() + nameSplit.slice(1);
  }

  return (process.env.APP_NAME.split(' ').join('-')+"-"+nameSplit +'.zip').toLowerCase();

}

gulp.task('release-zip', function(){

  var dest = process.env.STAGING + process.env.CURRENT_PLATFORM;

  return gulp.src(dest + "/**/*", { encoding: false })
  .pipe(zip(zipName(process.env.CURRENT_PLATFORM)))
  .pipe(gulp.dest(process.env.FINAL));

})



gulp.task("release", gulp.series('release-clean', 'release-zip'));