{{- define "app-base.volume" -}}
{{- if not .ctx.Values.persistence.existingClaim }}
---
apiVersion: v1
kind: PersistentVolumeClaim
metadata:
  name: {{ include "app-base.fullname" .ctx }}
  labels:
    {{- include "app-base.labels" .ctx | nindent 4 }}
  annotations:
    helm.sh/resource-policy: keep      # uninstalling never deletes your data
    {{- with .ctx.Values.annotations }}
    {{- toYaml . | nindent 4 }}
    {{- end }}
spec:
  accessModes: [ReadWriteOnce]
  {{- with .ctx.Values.persistence.storageClass }}
  storageClassName: {{ . }}
  {{- end }}
  resources:
    requests:
      storage: {{ .ctx.Values.persistence.size }}
{{- end }}
{{- end -}}
