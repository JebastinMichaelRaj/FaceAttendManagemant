OPTIONAL - offline face models
-------------------------------
By default the browser downloads the face-api.js models from the jsDelivr CDN.
To run fully offline, copy the contents of the "model" folder of the npm package
@vladmandic/face-api (version 1.7.12) into this folder, so that it contains
tiny_face_detector_model.*, face_landmark_68_model.* and face_recognition_model.*
(.bin weight files + their .json manifests):

    npm pack @vladmandic/face-api@1.7.12
    tar -xzf vladmandic-face-api-1.7.12.tgz package/model
    cp package/model/* wwwroot/models/

You also need dist/face-api.js locally (package/dist/face-api.js -> wwwroot/lib/face-api.js)
and to change the <script src> in Views/Students/Enroll.cshtml and Views/Attendance/Live.cshtml.
