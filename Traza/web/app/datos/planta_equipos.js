// TRAZA · datos de equipos para Arquitectura › Planta (IP y modelo bajo cada equipo). Editar aquí; «?» = por confirmar.
// Por central: «scada» (PC del SCADA) y, por bloque (U1, U2, COM…), una o dos líneas por lugar: «plc» = PLC del bloque;
// en las unidades, los lugares del dibujo (generador, turbina, rele, avr, hpu…); en los comunes, el código de sistema (TRAFO, SSP…).
export default {
  "_nota": "Datos de equipos para Arquitectura › Planta: por central, la PC del SCADA y, por bloque (U1, U2, COM…), una o dos líneas por lugar (plc = PLC del bloque; el resto son los lugares de la unidad o el código de sistema en los comunes). «?» = por confirmar. Fuente CHDJ: pantallas del SCADA, 03-12-2026.",
  "CHDJ": {
    "scada": "172.21.21.1 · PC GDS (InTouch)",
    "bloques": {
      "U1": {
        "plc": ["+Q1 · 172.21.21.101 · Siemens S7", "+QCM · .130 y .140 · panel .102"],
        "rele": ["GE Multilin SR489", "172.21.21.133 ?"],
        "avr": ["Basler DECS-250"],
        "generador": ["13 000 kVA · 13,8 kV", "514 rpm"],
        "transformador": ["Trafo 1 · 14,5 MVA", "69/13,8 kV"],
        "hpu": ["110 bar"],
        "turbina": ["Francis horizontal", "distribuidor 16 álabes"],
        "medidor": ["Medidor GR1"]
      },
      "U2": {
        "plc": ["+Q1 · 172.21.21.201 · Siemens S7", "+QCM · .230 y .240 · panel .202"],
        "rele": ["GE Multilin SR489", "172.21.21.233 ?"],
        "avr": ["Basler DECS-250"],
        "generador": ["13 000 kVA · 13,8 kV", "514 rpm"],
        "transformador": ["Trafo 2 · 14,5 MVA", "69/13,8 kV"],
        "hpu": ["110 bar"],
        "turbina": ["Francis horizontal", "distribuidor 16 álabes"],
        "medidor": ["Medidor GR2"]
      },
      "COM": {
        "plc": ["GDS · PLC .11 · panel .10", "Q03+COM · PLC .14"],
        "TRAFO": ["2 × 14,5 MVA · 69/13,8 kV", "salida a subestación Cubujuquí"]
      }
    }
  },
  // Desde aquí, datos leídos de la configuración de HISTORIAN03 (Tag, Topic, IOServer, IODriver; consulta 24, 03-12-2026):
  // topic = conexión del driver a un PLC o equipo; SIDIR = driver Siemens S7; MBTCP = Modbus TCP; Kepware = OPC UA.
  // Falta confirmar con las pantallas del SCADA: IP de cada PLC, modelos y datos de placa.
  "CUBU": {
    "scada": "172.21.11.1 · nodo IDAS (PC del SCADA ?)",
    "bloques": {
      "U1": { "plc": ["S7 · topic CUBU_U1 · 252 tags", "IDAS 172.21.11.1 · SIDIR"], "avr": ["Basler DECS-250", "Kepware + Modbus"] },
      "U2": { "plc": ["S7 · topic CUBU_U2 · 253 tags", "IDAS 172.21.11.1 · SIDIR"], "avr": ["Basler DECS-250", "Kepware"] },
      "COM": { "plc": ["S7 · topic CUBU_COMUN · 138 tags", "IDAS 172.21.11.1 · SIDIR"] },
      "ENB": { "plc": ["S7 · toma, desarenador, antecámara", "IDAS 172.21.11.1 · SIDIR"] }
    }
  },
  "CHPL": {
    "scada": "172.21.61.1 · nodo IDAS (PC del SCADA ?)",
    "bloques": {
      "U1": { "plc": ["S7 · topic CHPL_U1 · 189 tags", "IDAS 172.21.61.1 · SIDIR"], "avr": ["Basler DECS-200", "Kepware + Modbus"],
              "medidor": ["ION7650 · Kepware"], "cojde": ["vibración: CHPL_U1_VIB"], "transformador": ["monitor Coretec 4 ?"] },
      "U2": { "plc": ["S7 · topic CHPL_U2 · 189 tags", "IDAS 172.21.61.1 · SIDIR"], "avr": ["Basler DECS-200", "Kepware"],
              "medidor": ["ION7650 · Kepware"], "cojde": ["vibración: CHPL_U2_VIB"], "transformador": ["monitor Coretec 4 ?"] },
      "COM": { "plc": ["S7 · topics CHPL_COMUN y CHPL_TOMA", "IDAS 172.21.61.1 · SIDIR"], "MET": ["ION7650 · Modbus"] },
      "ENB": { "plc": ["S7 · toma, embalse, antecámara", "IDAS 172.21.61.1 · SIDIR"] }
    }
  },
  "CHLE": {
    "scada": "172.21.71.1 · nodo IDAS (PC del SCADA ?)",
    "bloques": {
      "U1": { "plc": ["S7 · topic CHLE_U1 · 172 tags", "HISTORIAN03 directo (+8 IDAS .71.1)"], "avr": ["Basler DECS-250", "Kepware"] },
      "U2": { "plc": ["S7 · topic CHLE_U2 · 163 tags", "HISTORIAN03 directo (+10 IDAS .71.1)"], "avr": ["Basler DECS-250", "Kepware"] },
      "COM": { "plc": ["S7 · topic CHLE_COMUN · 36 tags", "HISTORIAN03 directo · SIDIR"], "MET": ["ION7650 · Modbus"], "SSP": ["reconectador · DNP3 (Kepware)"] },
      "ENB": { "plc": ["S7 · toma y limpieza de embalse", "HISTORIAN03 directo · SIDIR"] }
    }
  },
  "CHAZ2": {
    "scada": "172.21.82.11 · nodo IDAS (PC del SCADA ?)",
    "bloques": {
      "U1": { "plc": ["S7 · topic CHAZ_S2_U1 · 232 tags", "IDAS 172.21.82.11 · SIDIR"], "avr": ["Basler DECS-200", "Kepware"], "medidor": ["PM800 · Modbus"] },
      "U2": { "plc": ["S7 · topic CHAZ_S2_U2 · 226 tags", "IDAS 172.21.82.11 · SIDIR"], "avr": ["Basler DECS-200", "Kepware"], "medidor": ["PM800 · Modbus"] },
      "COM": { "plc": ["S7 · topic CHAZ_S2_COMUN · 47 tags", "HISTORIAN03 directo · SIDIR"], "MET": ["ION7550 · Modbus"] }
    }
  },
  "CHAZ1": {
    "scada": "sin nodo IDAS: HISTORIAN03 lee el PLC directo",
    "bloques": {
      "U1": { "plc": ["S7 · topic CHAZ_S1_U1 · 124 tags", "HISTORIAN03 directo · SIDIR"], "avr": ["Basler DECS-200", "Kepware"] }
    }
  },
  "CHOCO1": {
    "scada": "172.21.51.1 ? · HISTORIAN03 lee los PLC directo",
    "bloques": {
      "U1": { "plc": ["S7 · topic CHOCO1_U1 · 171 tags", "HISTORIAN03 directo · SIDIR"], "avr": ["Basler DECS-250", "Kepware"],
              "medidor": ["ION7650 · Modbus"], "turbina": ["regulador: CHOCO1_REG_VEL"] }
    }
  },
  "CHOCO2": {
    "scada": "172.21.52.1 ? · HISTORIAN03 lee los PLC directo",
    "bloques": {
      "U1": { "plc": ["S7 · topic CHOCO2_U1 · 249 tags", "HISTORIAN03 directo · SIDIR"], "avr": ["Basler DECS-250", "Kepware"],
              "medidor": ["ION7650 · Modbus"], "turbina": ["regulador: CHOCO2U1_REG_VEL"] },
      "U2": { "plc": ["S7 · topic CHOCO2_U2 · 240 tags", "HISTORIAN03 directo · SIDIR"], "avr": ["Basler DECS-250", "Kepware"],
              "medidor": ["ION7600 · Modbus"], "turbina": ["regulador: CHOCO2U2_REG_VEL"] }
    }
  },
  "CHOCO3": {
    "scada": "172.21.53.1 ? · HISTORIAN03 lee los PLC directo",
    "bloques": {
      "U1": { "plc": ["S7 · topic CHOCO3 · 223 tags", "HISTORIAN03 directo · SIDIR"], "avr": ["Basler DECS-250", "Kepware"],
              "medidor": ["ION7600 · Modbus"], "turbina": ["regulador: CHOCO3_REG_VEL"] }
    }
  }
};
