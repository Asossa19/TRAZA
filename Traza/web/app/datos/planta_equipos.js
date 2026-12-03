// TRAZA · datos de equipos para Arquitectura › Planta (IP y modelo bajo cada equipo). Editar aquí; «?» = por confirmar.
// Por central: «scada» (PC del SCADA) y, por bloque (U1, U2, COM…), una o dos líneas por lugar: «plc» = PLC del bloque;
// en las unidades, los lugares del dibujo (generador, turbina, rele, avr, hpu…); en los comunes, el código de sistema (SUB, SAX…).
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
        "SUB": ["2 × 14,5 MVA · 69/13,8 kV", "salida a subestación Cubujuquí"]
      }
    }
  }
};
