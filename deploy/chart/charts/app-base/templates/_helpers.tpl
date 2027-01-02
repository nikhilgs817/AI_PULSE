{{- define "app-base.fullname" -}}
{{- if .Values.fullnameOverride -}}{{- .Values.fullnameOverride | trunc 55 | trimSuffix "-" -}}
{{- else if contains .Chart.Name .Release.Name -}}{{- .Release.Name | trunc 55 | trimSuffix "-" -}}
{{- else -}}{{- printf "%s-%s" .Release.Name .Chart.Name | trunc 55 | trimSuffix "-" -}}{{- end -}}
{{- end -}}

{{- define "app-base.selector" -}}
app.kubernetes.io/name: {{ .Chart.Name }}
app.kubernetes.io/instance: {{ .Release.Name }}
{{- end -}}

{{- define "app-base.labels" -}}
{{ include "app-base.selector" . }}
app.kubernetes.io/version: {{ .Chart.AppVersion | quote }}
app.kubernetes.io/managed-by: {{ .Release.Service }}
helm.sh/chart: {{ printf "%s-%s" .Chart.Name .Chart.Version }}
{{- with .Values.labels }}
{{ toYaml . }}
{{- end }}
{{- end -}}

{{/* The port where the app answers a Command Center on the same private network, or nothing when that is off. */}}
{{- define "app-base.commandCenter" -}}
{{- with .ctx.Values.commandCenter }}{{- if .enabled }}{{- .port | default 8799 }}{{- end }}{{- end }}
{{- end -}}

{{- define "app-base.metadata" -}}
labels:
  {{- include "app-base.labels" .ctx | nindent 2 }}
{{- with .ctx.Values.annotations }}
annotations:
  {{- toYaml . | nindent 2 }}
{{- end }}
{{- end -}}
