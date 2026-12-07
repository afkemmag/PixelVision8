const gulp = require('gulp');
const fs = require('fs');
const { rm } = require('node:fs/promises');
const zip = require('gulp-zip').default;

// Set the path to the .csproj file
process.env.SCRIPTS = "./Build/"
process.env.STAGING = "./Releases/Source/"

var unityFiles  = process.env.SCRIPTS + 'Templates/runner-files.json'
var templatePath  = process.env.SCRIPTS + "Templates/UnityRunner/**/*"
var templateStaging  = process.env.STAGING + "UnityRunner/"
// var finalPath  = process.env.FINAL + "UnityRunner/"
var codeDestination  = "./" + templateStaging + "Assets/"

gulp.task('unity-clean', function () {
    return rm(templateStaging, { recursive: true, force: true });
  });

gulp.task('unity-template', function(cb) {
    
    return gulp.src(templatePath, { allowEmpty: true, encoding: false })
    .pipe(gulp.dest(templateStaging));

    }

);

gulp.task('unity-copy-code', function(cb) {
    
    // Read the file list
    var json = fs.readFileSync(unityFiles);

    // Parse the files
    var files = JSON.parse(json)["unity"];

    if(files.length == 0){
        return cb();
    }    

    return gulp.src(files, {
        base: './', allowEmpty: true, encoding: false
        }).pipe(gulp.dest(codeDestination));
    
    }

);

gulp.task('unity-zip', function(){

    var dest = process.env.FINAL + "UnityRunner";
  
    return gulp.src(templateStaging + "/**/*", { encoding: false })
    .pipe(zip("UnityRunner.zip"))
    .pipe(gulp.dest(process.env.FINAL));
  
  })

gulp.task("build-unity-project", gulp.series('unity-clean', 'unity-template', 'unity-copy-code', 'unity-zip'));