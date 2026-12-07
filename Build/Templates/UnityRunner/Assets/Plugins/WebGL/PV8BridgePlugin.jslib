mergeInto(LibraryManager.library, {
  
  GetURL: function () {

	var returnStr = window.gameURL;
    var bufferSize = lengthBytesUTF8(returnStr) + 1;
    var buffer = _malloc(bufferSize);
    stringToUTF8(returnStr, buffer, bufferSize);
    return buffer;

  }

});