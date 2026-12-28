// Creates a dotnet template project

const gulp = require('gulp');
const { rm } = require('node:fs/promises');
const dest = './Releases/DotnetTemplate';

// Delete the old project
gulp.task('dotnet-clean', function () {
    return rm(dest, { recursive: true, force: true });
  })

gulp.task('dotnet-template-config', function() {
    return gulp.src("./Build/Templates/Dotnet/.template.config/**/*")
        .pipe(gulp.dest(`${dest}/.template.config`));
    }
);

gulp.task('dotnet-tasks', function() {
    return gulp.src("./Build/Templates/Dotnet/.vscode/**/*", { allowEmpty: true })
        .pipe(gulp.dest(`${dest}/.vscode`));
    }
);

gulp.task('dotnet-copy-contents', function() {
    return gulp.src(["Content/**/*","!Content/*.json"], { encoding: false })
        .pipe(gulp.dest(`${dest}/App/Content`));
    }
);

gulp.task('dotnet-copy-game', function() {
    return gulp.src("./Build/Templates/EmptyDisk/**/*", { encoding: false })
        .pipe(gulp.dest(`${dest}/Game`));
    }
);

gulp.task('dotnet-copy-program', function() {
    return gulp.src("./Runners/Desktop/Program.cs")
        .pipe(gulp.dest(`${dest}/App`));
    }
);

gulp.task('dotnet-copy-files', function() {
    return gulp.src([
        './Build/Templates/Dotnet/**/*', '!./Build/Templates/Dotnet/App/{bin,obj}/**',
        '!./Build/Templates/Dotnet/node_modules/**', '.gitignore', 'gulpfile.js', 'LICENSE.txt'
    ], { encoding: false })
        .pipe(gulp.dest(dest));
    }
);

gulp.task('dotnet-build-files', function() {
    return gulp.src([
        './Build/Tasks/platforms/osx-x64.js', './Build/Tasks/platforms/linux-x64.js', './Build/Tasks/build.js',
        './Build/Tasks/release.js', './Build/Templates/Info.plist', './Build/Templates/Linux/install.sh'
    ], { base: './Build' })
        .pipe(gulp.dest(`${dest}/Build`));
    }
);

gulp.task('dotnet-copy-dlls', function() {
    return gulp.src('./Runners/Desktop/bin/Debug/Pixel Vision 8.dll', { encoding: false })
        .pipe(gulp.dest(`${dest}/App/Libs`));
    }
);

gulp.task('build-dotnet-template', gulp.series(
    'dotnet-clean', 'dotnet-copy-files', 'dotnet-template-config', 'dotnet-tasks',
    'dotnet-copy-contents', 'dotnet-copy-game', 'dotnet-build-files',
    'build-desktop-runner-task', 'dotnet-copy-dlls', 'dotnet-copy-program'
));

/*
DotnetTemplate
  -.vscode
  - App
  - Build
  - Game
  .gitignore
  gulpfile.js
  package.json
  README.md
  LICENSE.txt
*/