{{/*
Everything one app needs. Call it once:

  {{ include "app-base.all" (dict "ctx" . "app" $app "env" $env) }}

app: port (the web page), privatePort (optional, never given an ingress), uid, dataPath, health, ready
env: the app's own plain settings; empty ones are left out
*/}}
{{- define "app-base.all" -}}
{{ include "app-base.deployment" . }}
{{ include "app-base.service" . }}
{{ include "app-base.ingress" . }}
{{ include "app-base.volume" . }}
{{- end -}}
