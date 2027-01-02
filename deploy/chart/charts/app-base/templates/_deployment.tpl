{{- define "app-base.deployment" -}}
---
apiVersion: apps/v1
kind: Deployment
metadata:
  name: {{ include "app-base.fullname" .ctx }}
  {{- include "app-base.metadata" . | nindent 2 }}
spec:
  replicas: 1
  strategy:
    type: Recreate       # two copies must never write to the same data
  selector:
    matchLabels:
      {{- include "app-base.selector" .ctx | nindent 6 }}
  template:
    metadata:
      labels:
        {{- include "app-base.labels" .ctx | nindent 8 }}
      {{- with .ctx.Values.annotations }}
      annotations:
        {{- toYaml . | nindent 8 }}
      {{- end }}
    spec:
      automountServiceAccountToken: false
      {{- with .ctx.Values.imagePullSecrets }}
      imagePullSecrets:
        {{- toYaml . | nindent 8 }}
      {{- end }}
      securityContext:
        runAsNonRoot: true
        runAsUser: {{ .app.uid }}
        runAsGroup: {{ .app.uid }}
        fsGroup: {{ .app.uid }}
        seccompProfile:
          type: RuntimeDefault
      containers:
        - name: app
          image: "{{ .ctx.Values.image.repository }}:{{ .ctx.Values.image.tag | default .ctx.Chart.AppVersion }}"
          imagePullPolicy: {{ .ctx.Values.image.pullPolicy }}
          ports:
            - name: web
              containerPort: {{ .app.port }}
            {{- if .app.privatePort }}
            - name: private
              containerPort: {{ .app.privatePort }}
            {{- end }}
            {{- with include "app-base.commandCenter" . }}
            - name: command
              containerPort: {{ . }}
            {{- end }}
          {{- $env := merge (deepCopy (.ctx.Values.env | default dict)) .env }}
          env:
            {{- range $name := keys $env | sortAlpha }}
            {{- if get $env $name | toString }}
            - name: {{ $name }}
              value: {{ get $env $name | toString | quote }}
            {{- end }}
            {{- end }}
            {{- with include "app-base.commandCenter" . }}
            - name: CC_PRIVATE_PORT
              value: {{ . | quote }}
            {{- end }}
          {{- with .ctx.Values.secrets }}
          envFrom:
            {{- range . }}
            - secretRef:
                name: {{ . }}
            {{- end }}
          {{- end }}
          securityContext:
            allowPrivilegeEscalation: false
            readOnlyRootFilesystem: true
            capabilities:
              drop: [ALL]
          startupProbe:
            httpGet: {path: {{ .app.health }}, port: web}
            periodSeconds: 5
            failureThreshold: 60
          livenessProbe:
            httpGet: {path: {{ .app.health }}, port: web}
            periodSeconds: 30
          readinessProbe:
            httpGet: {path: {{ .app.ready }}, port: web}
            periodSeconds: 10
          resources:
            {{- toYaml .ctx.Values.resources | nindent 12 }}
          volumeMounts:
            - name: data
              mountPath: {{ .app.dataPath }}
            - name: tmp
              mountPath: /tmp
      volumes:
        - name: data
          persistentVolumeClaim:
            claimName: {{ .ctx.Values.persistence.existingClaim | default (include "app-base.fullname" .ctx) }}
        - name: tmp
          emptyDir: {}
{{- end -}}
