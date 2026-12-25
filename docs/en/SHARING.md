# Sharing images and texts

[Deutsch](../TEILEN.md) · [Back to overview](../../README.md)

The client uploads an image or a long text to a server you choose and only sends the link to the chat. Others need nothing special. No server is preconfigured.

## Setting up a server

The client reads the `.sxcu` files of the program [ShareX](https://getsharex.com/docs/custom-uploader). Zipline, XBackBone, Chibisafe, Slink and many others offer such a file for download. ShareX itself is not needed.

1. Open "Settings", then "Set up upload servers …". The window also appears by itself the first time you share.
2. Choose the `.sxcu` file. You see where images and texts will go and can choose both separately.

For texts there is also the [dpaste.com](https://dpaste.com) template: no account, texts expire after 30 days. It is based on the service's description and has not been tested with it.

## Sharing an image

- Pick it with the image icon or paste it from the clipboard with Ctrl+V. PNG, JPEG, GIF and WebP up to 64 MB are possible. On Linux, pasting large images needs `xclip` or `wl-clipboard`; the file picker works without.
- Before uploading, the client shows the image and the server. Nothing goes online until you confirm.
- Location, camera, comments and your file name are removed first. The rotation of JPEG photos and colour profiles are kept, and the image loses no quality. What is visible in the picture of course stays visible.

## Sharing text or code

- If you send more than five lines, the client asks. "As a link …" uploads the text instead.
- Share shorter texts through the formatting menu, "Share text as a link".
- Before uploading you see the text and the server, can still edit it and choose the format. Whether the server renders Markdown or code nicely depends on the server. File servers receive a file with a matching extension.

## For both

- If nothing progresses for 45 seconds, the client aborts the upload with a message. You can try again right away.
- Anyone with the link can view the content. In encrypted private chats too, only the link is encrypted, not what is on the server.

## My uploads

In the formatting menu or in the settings.

- The client remembers the last 200 uploads on this computer. If the server returns a deletion link, you can remove the content with it.
- With Zipline the client also shows everything on the server and deletes permanently after asking. It recognises Zipline by the address `/api/upload` and the key in the `.sxcu` file. This is based on the API description and has not been tested with a real server.

## Writing your own files

An `.sxcu` file is a text file. The following examples are based on the providers' descriptions but have not been tested with the real services.

No account; images stay permanently and cannot be deleted:

```json
{
  "Version": "17.0.0",
  "Name": "Catbox",
  "DestinationType": "ImageUploader",
  "RequestMethod": "POST",
  "RequestURL": "https://catbox.moe/user/api.php",
  "Body": "MultipartFormData",
  "Arguments": { "reqtype": "fileupload" },
  "FileFormName": "fileToUpload",
  "URL": "{response}"
}
```

With your own key from [api.imgbb.com](https://api.imgbb.com), here expiring after 30 days (in seconds):

```json
{
  "Version": "17.0.0",
  "Name": "ImgBB",
  "DestinationType": "ImageUploader",
  "RequestMethod": "POST",
  "RequestURL": "https://api.imgbb.com/1/upload",
  "Parameters": { "key": "YOUR_KEY", "expiration": "2592000" },
  "Body": "MultipartFormData",
  "FileFormName": "image",
  "URL": "{json:data.url}",
  "DeletionURL": "{json:data.delete_url}",
  "ErrorMessage": "{json:error.message}"
}
```

Your own Zipline server. The file Zipline generates itself is better:

```json
{
  "Version": "17.0.0",
  "Name": "Zipline",
  "DestinationType": "ImageUploader",
  "RequestMethod": "POST",
  "RequestURL": "https://images.example/api/upload",
  "Headers": { "Authorization": "YOUR_TOKEN" },
  "Body": "MultipartFormData",
  "FileFormName": "file",
  "URL": "{json:files[0].url}",
  "ErrorMessage": "{json:error}"
}
```

## What is supported

- Sending as `MultipartFormData`, `Binary`, `FormURLEncoded` or `JSON` with `POST`, `PUT` or `PATCH`.
- Images go to servers with `ImageUploader` or `FileUploader`. Texts go to `TextUploader` (with `{input}`) or as a file to `FileUploader`.
- The placeholders `response`, `responseurl`, `header`, `json` (simple paths), `xml`, `regex`, `filename`, `input`, `base64` and `random`, also in the old notation with `$`.
- Placeholders that prompt on every upload (`inputbox`, `select`, `outputbox`) are not supported.

## Security

- An `.sxcu` file often contains a key. Don't pass it on and don't use files from strangers, because it determines where your content goes. The client stores it readable in the folder `upload-server` in its settings folder. It is not included in backups.
- If a server redirects, the client does not follow. Otherwise content and key could end up with someone else.
- Without HTTPS the client warns, but allows it for servers in your own network.
