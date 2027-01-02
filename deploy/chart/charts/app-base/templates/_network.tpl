{{- define "app-base.service" -}}
---
apiVersion: v1
kind: Service
metadata:
  name: {{ include "app-base.fullname" .ctx }}
  {{- include "app-base.metadata" . | nindent 2 }}
spec:
  type: {{ .ctx.Values.service.type }}
  selector:
    {{- include "app-base.selector" .ctx | nindent 4 }}
  ports:
    - name: web
      port: {{ .app.port }}
      targetPort: web
{{- if and .app.privatePort .ctx.Values.private.enabled }}
---
apiVersion: v1
kind: Service
metadata:
  name: {{ include "app-base.fullname" .ctx }}-private
  {{- include "app-base.metadata" . | nindent 2 }}
spec:
  type: {{ .ctx.Values.private.type }}
  selector:
    {{- include "app-base.selector" .ctx | nindent 4 }}
  ports:
    - name: private
      port: {{ .app.privatePort }}
      targetPort: private
{{- end }}
{{- with include "app-base.commandCenter" . }}
---
apiVersion: v1
kind: Service
metadata:
  name: {{ include "app-base.fullname" $.ctx }}-control      # its own service, so it never follows private.type out of the cluster
  {{- include "app-base.metadata" $ | nindent 2 }}
spec:
  type: ClusterIP
  selector:
    {{- include "app-base.selector" $.ctx | nindent 4 }}
  ports:
    - name: command
      port: {{ . }}
      targetPort: command
{{- end }}
{{- end -}}

{{- define "app-base.ingress" -}}
{{- if .ctx.Values.ingress.enabled }}
{{- $host := required "ingress.host is needed when ingress is on" .ctx.Values.ingress.host }}
---
apiVersion: networking.k8s.io/v1
kind: Ingress
metadata:
  name: {{ include "app-base.fullname" .ctx }}
  labels:
    {{- include "app-base.labels" .ctx | nindent 4 }}
  {{- with merge (deepCopy (.ctx.Values.ingress.annotations | default dict)) (.ctx.Values.annotations | default dict) }}
  annotations:
    {{- toYaml . | nindent 4 }}
  {{- end }}
spec:
  {{- with .ctx.Values.ingress.className }}
  ingressClassName: {{ . }}
  {{- end }}
  {{- with .ctx.Values.ingress.tlsSecret }}
  tls:
    - hosts: [{{ $host | quote }}]
      secretName: {{ . }}
  {{- end }}
  rules:
    - host: {{ $host | quote }}
      http:
        paths:
          - path: /
            pathType: Prefix
            backend:
              service:
                name: {{ include "app-base.fullname" .ctx }}
                port:
                  name: web
{{- end }}
{{- end -}}
