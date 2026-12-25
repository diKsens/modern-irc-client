# ZNC mit dem Modul von Modern IRC Client, ohne Compiler und Build-Werkzeuge.
# Bauen und starten: siehe compose.yml.
FROM znc:1.10.3 AS full
# Eigene C++-Module lassen sich damit nicht mehr übersetzen, Python-Module laufen weiter.
RUN apk del --no-network build-base cmake icu-dev openssl-dev perl \
    && rm -rf /opt/znc/include /opt/znc/share/pkgconfig /opt/znc/lib/pkgconfig \
              /opt/znc/lib/znc/perl* /opt/znc/lib/znc/modperl* /opt/znc/bin/znc-buildmod \
              /startup-sequence/30-build-modules.sh
COPY modernirc.py /opt/znc/lib/znc/modernirc.py

FROM scratch
COPY --from=full / /
VOLUME /znc-data
ENTRYPOINT ["/entrypoint.sh"]
