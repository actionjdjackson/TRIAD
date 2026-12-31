// Direct REBEL-6 path for the legacy R2R parser, assembler and simulator.
#include <fstream>
#include <iostream>
#include <iterator>
#include <string>
#include "Parsers/lexer.h"
#include "Parsers/parser.h"
#include "Expressions/all_expressions.h"
#include "Assemblers/REBEL6/assembler.h"
#include "Assemblers/REBEL6/executableprogram.h"
#include "Simulators/REBEL6/simulator.h"

int main(int argc, char **argv) {
    if (argc != 2) return 2;
    std::ifstream input(argv[1]);
    if (!input) return 3;
    std::string source((std::istreambuf_iterator<char>(input)), {});
    source += '\n';
    Lexer lexer(source);
    Parser parser(&lexer);
    Expressions::ExpressionList expressions;
    parser.parse(expressions);
    Assemblers::REBEL6::ExecutableProgram program;
    Assemblers::REBEL6::Assembler assembler(expressions, program);
    assembler.init();
    assembler.run();
    Simulators::REBEL6::Simulator sim;
    std::cout << "R6B DIRECT SIMULATION" << std::endl;
    sim.run(program);
    std::cout << "R6B steps=" << sim.getNumberOfRanInstructions() << std::endl;
    expressions.remove_if([](const Expressions::Expression *e) { delete e; return true; });
}
