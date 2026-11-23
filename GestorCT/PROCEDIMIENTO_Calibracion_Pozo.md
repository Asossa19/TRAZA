# Procedimiento: verificación y caracterización del pozo Fluke 9143

**Gestor CT · Coopelesca Generación · Unidad de Automatización**
Versión 1 (2026-11-20). Lo ejecuta la Estación: *Equipo → Calibración del pozo*.

## 1. Objetivo
Determinar en casa, con trazabilidad, la desviación de la indicación del pozo Fluke 9143 respecto de la temperatura real del bloque en la zona de medición, junto con su incertidumbre. Caracterizar además la estabilidad, el gradiente axial y la histéresis.
Esta versión **no ajusta** las constantes del equipo: solo las lee y las registra.

## 2. Alcance
- Bloque (fuente de calor) del 9143, de 33 a 350 °C, con el inserto y el agujero indicados en el registro.
- La lectora de proceso (-P) **no** se calibra con este procedimiento. Su exactitud entra en la incertidumbre con la especificación de Fluke. Si se dispone de resistencias patrón, se calibra con el procedimiento de Fluke §7.4.

## 3. Referencias
- Fluke, *9142/9143/9144 Field Metrology Well Technical Guide*, rev. 7A2201:
  - §2.1: especificaciones (tablas 2 y 3);
  - §7.5: calibración de la fuente de calor (tablas 14 a 17).
- EURAMET cg-13 v3.0 (2015), *Calibration of Temperature Block Calibrators*.
- JCGM 100:2008 (GUM): evaluación de la incertidumbre.

## 4. Patrones y equipos
| Elemento | Requisito |
|---|---|
| Sonda de referencia en CH1 (PRT, 4 hilos) | Certificado vigente de un laboratorio acreditado, con coeficientes CVD (R0, α, δ, β) e incertidumbre U (k = 2). Registrado en el Gestor CT (*Equipo → Patrones*). |
| Coeficientes en el 9143 | Deben ser **iguales** a los del certificado. La Estación los lee y los compara; si no coinciden, la calibración no se puede enviar. |
| Inserto | El del equipo, con un agujero adecuado al diámetro de la sonda (holgura de 0,5 mm como máximo, según cg-13). |
| Sonda de elemento corto (≤ 5 mm) | Opcional, para el gradiente axial. Sin ella, el gradiente se mide con la sonda de referencia y se toma con criterio conservador. |

## 5. Condiciones
- Ambiente de 13 a 33 °C, sin corrientes de aire sobre el pozo.
- Pozo encendido al menos 30 minutos antes de empezar.
- La sonda de referencia se inserta **hasta el fondo** del agujero. La zona de medición son los últimos 40 mm.

## 6. Pasos (los guía la Estación)
1. Conectar el pozo y abrir *Equipo → Calibración del pozo*.
2. Comprobar el patrón:
   - el certificado de la sonda está registrado y vigente;
   - los coeficientes del 9143 coinciden con el certificado (✔).
3. Leer las constantes del 9143. Quedan registradas "como se encontraron".
4. Elegir el procedimiento. **Procedimiento Fluke completo:**
   - puntos de 33, 100, 200, 275 y 350 °C, primero subiendo y luego bajando;
   - en cada punto: estabilidad del equipo, **remojo de 30 min** y **40 lecturas cada 20 s** de la referencia y de la indicación;
   - gradiente en 33, 100, 200 y 350 °C: subir la sonda **40 mm**, 30 min de remojo y 40 lecturas.
5. Anotar el inserto, el agujero y la temperatura ambiente, e iniciar.
6. Cuando la Estación lo pide (con aviso sonoro), subir o bajar la sonda y confirmar.
7. Al terminar, revisar el informe y **enviarlo al servidor**. El ingeniero lo aprueba o lo rechaza en el Gestor CT (*Equipo*).

## 7. Cálculos
| Magnitud | Cálculo |
|---|---|
| Desviación (cg-13) | indicación del pozo − temperatura de la referencia. Corrección = −desviación. |
| Desviación del punto | Promedio de las series subiendo y bajando. |
| Estabilidad | 2σ de las lecturas de la referencia (Fluke) y rango en 30 min (cg-13). |
| Gradiente axial | dt = t(40 mm) − t(fondo). |
| Histéresis | \|desviación subiendo − desviación bajando\|. |

**Incertidumbre (por punto, k = 2).** Son las contribuciones de u, combinadas en cuadratura:

| Contribución | u |
|---|---|
| Referencia | U_cert / 2 |
| Lectora CH1 | especificación de Fluke / √3 |
| Resolución | 0,01 / (2√3) |
| Repetibilidad | s / √n |
| Estabilidad | rango / (2√3) |
| Histéresis | \|Δ\| / (2√3) |
| Homogeneidad axial | dt / √3, o la especificación si es mayor o si no se midió con sonda corta |
| Diferencia entre agujeros | especificación / √3 |
| Carga | especificación / √3 |

## 8. Criterios de aceptación (Fluke, tablas 15 y 16; regla de aceptación simple)
| Criterio | 33 °C | 100 °C | 200 °C | 275 °C | 350 °C |
|---|---|---|---|---|---|
| Exactitud (\|desviación\|) | ±0,2 | ±0,2 | ±0,2 | ±0,2 | ±0,2 |
| Estabilidad 2σ | 0,020 | 0,020 | 0,020 | 0,025 | 0,030 |
| Gradiente 40 mm | ±0,04 | ±0,08 | ±0,10 | (interp.) | ±0,20 |
| Histéresis | 0,03 °C (máxima) | | | | |

El pozo es **conforme** si cumple todos los criterios y la calibración quedó completa.
Si no es conforme, ver la sección 11 (ajuste) o enviarlo al servicio técnico.

## 9. Registros
- La Estación guarda cada calibración en `datos\calibraciones` (JSON con todas las lecturas y muestras).
- El servidor guarda el paquete completo comprimido, con su huella SHA-256 como acuse.
- El informe (PDF) incluye la desviación y la U por punto, el presupuesto de incertidumbre, las constantes como se encontraron, el patrón y su certificado, las limitaciones y la revisión del ingeniero.

## 10. Intervalo
- Anual (365 días desde la calibración aprobada). El tablero del Gestor CT avisa el vencimiento.
- Recomendado: verificación intermedia cada 3 meses (un punto a 200 °C, o punto de hielo con la sonda de referencia).
- La sonda de referencia se recalibra según su certificado (normalmente cada año).

## 11. Limitaciones y siguientes etapas
- Es una calibración **interna** trazable; **no es una calibración acreditada** (ECA).
- No mide la diferencia entre agujeros ni el efecto de carga: usa la especificación de Fluke.
- **Ajuste** de las constantes `TEMP 1–3` y `GRAD 1–3` (Fluke §7.5.5 y §7.5.6): etapa siguiente. Requiere la contraseña del 9143, el respaldo de los valores originales y una verificación "como quedó" obligatoria.
